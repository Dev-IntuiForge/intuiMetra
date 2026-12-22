using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.Json;
using IntuiMetra.Agents.Contract;
using Npgsql;
using NpgsqlTypes;

// IntuiMetra.Loader: runs a data agent and loads what it sends into core (design note §6.1b).
//   INTUIMETRA_LOADER_DB   PostgreSQL connection string (never on the command line)
//   --agent <exe>          the agent to run
//   --source RP9           its source system
//   --full                 ignore the watermark and re-read everything (merges; never truncates)
//   --history 10           years of documents a first load reads, from 1 January; or a date; or all (D87).
//                          Fixed then: the opening balance covers what is before it, so moving it would count stock twice
//   --block 20000          the most records (documents and their lines) in one transaction
//   --timings              show each block
//   -- <arguments>         passed to the agent
var split = Array.IndexOf(args, "--");
var own = split < 0 ? args : args[..split];
var agentArgs = split < 0 ? [] : args[(split + 1)..];
string Required(string name) => Array.IndexOf(own, name) is >= 0 and var i && i + 1 < own.Length ? own[i + 1] : throw new ArgumentException($"{name} is required.");

try
{
    var agentPath = Path.GetFullPath(Required("--agent"));
    var source = Required("--source");
    var full = own.Contains("--full");
    var blockSize = own.Contains("--block") ? int.Parse(Required("--block")) : 20000;
    if (blockSize < 1) throw new ArgumentException("--block must be at least 1.");
    await using var data = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("INTUIMETRA_LOADER_DB")
        ?? throw new InvalidOperationException("INTUIMETRA_LOADER_DB is not set."));
    // The log connection commits as it goes, so a failed run is still on record.
    await using var log = await Open(data);
    await using var load = await Open(data);

    // One run per source at a time.
    if (!(bool)(await Scalar(log, "SELECT pg_try_advisory_lock(hashtext('intuimetra.loader.' || $1))", source))!)
        throw new InvalidOperationException($"Another load of {source} is running.");

    var agentId = (string)(await Scalar(log, """
        WITH found AS (SELECT a.id FROM sync.agent a JOIN core.source_system s ON s.id = a.source_system_id WHERE s.code = $1 AND a.host_name = $2),
             added AS (INSERT INTO sync.agent (id, source_system_id, name, host_name, tier)
                       SELECT core.new_id(), s.id, s.code || ' agent', $2, 'POA' FROM core.source_system s WHERE s.code = $1 AND NOT EXISTS (SELECT 1 FROM found) RETURNING id)
        SELECT id::text FROM found UNION ALL SELECT id::text FROM added
        """, source, Environment.MachineName) ?? throw new InvalidOperationException($"Unknown source system {source}."));
    var runId = (string)(await Scalar(log, "INSERT INTO sync.sync_run (id, agent_id, run_kind, started_local, status) VALUES (core.new_id(), $1, $2, localtimestamp(0), 'RUNNING') RETURNING id::text",
        agentId, full ? "FULL" : "POLL"))!;
    // Shared by every agent of the source. One that was loaded before this setting existed has everything.
    var known = (string?)await Scalar(log, "SELECT coalesce(replace(min(a.history_from)::text, '0001-01-01', 'all'), CASE WHEN count(w.*) > 0 THEN 'all' END) FROM sync.agent a JOIN core.source_system s ON s.id = a.source_system_id LEFT JOIN sync.sync_watermark w ON w.agent_id = a.id AND w.entity LIKE '%_document' WHERE s.code = $1", source);
    var asked = own.Contains("--history") ? Required("--history") : null;
    var wanted = known is not null && (asked is null || int.TryParse(asked, out _)) ? known : History(asked ?? "10");   // a number of years is only for the first load
    if (known is not null && wanted != known)
        throw new InvalidOperationException($"{source} was first loaded with history from {known}. It can't change now: the opening balance covers what is before it.");
    var committed = 0;
    try
    {
        var watermark = full ? null : (string?)await Scalar(log, "SELECT CASE WHEN count(*) = 4 THEN min(watermark_text) END FROM sync.sync_watermark WHERE agent_id = $1 AND entity IN ('sales_document', 'receipt_document', 'transfer_document', 'adjustment_document')", agentId);   // the oldest; one missing means it was never read
        // The whole run is staged first. The source is released as soon as it has been read, however long the
        // load takes, and an agent that stops early has changed nothing.
        await Execute(load, "CREATE TEMP TABLE incoming (block int, entity text, company text, key text, data jsonb)");
        string[] period = [.. watermark is null ? Array.Empty<string>() : ["--since", watermark], .. wanted == "all" ? Array.Empty<string>() : ["--from", wanted]];
        var (rows, others, blocks) = await Receive(load, agentPath, [.. agentArgs, .. period], blockSize);
        var hello = others[0];
        if (hello.Source != source) throw new InvalidOperationException($"The agent reads {hello.Source}, not {source}.");
        await Execute(load, "CREATE INDEX ON incoming (block); ANALYZE incoming");

        var sql = await Sections(Schema(source));
        if (blocks.Keys.FirstOrDefault(e => !Loading.Entities.Contains(e)) is { } unknown) throw new InvalidDataException($"The agent sent {unknown}, which this loader doesn't know.");
        await Execute(load, sql["setup"]);
        if (known is null) await Scalar(log, "UPDATE sync.agent SET history_from = $2::date WHERE id = $1", agentId, wanted == "all" ? "0001-01-01" : wanted);   // before the first block
        await Scalar(load, "SELECT set_config('loader.source', (SELECT id::text FROM core.source_system WHERE code = $1), false) || set_config('loader.run', $2, false) || set_config('loader.block', '-1', false)", source, runId);
        foreach (var m in others.Where(m => m.Type == "lookup"))
            await Scalar(load, $"INSERT INTO {Schema(source)}.lookup_map (lookup_table, source_company, source_code, source_text, lookup_code) VALUES ($1, $2, $3, $4, $5) ON CONFLICT DO NOTHING",
                m.Entity!, m.Company ?? "", m.Key!, (object?)m.Text ?? DBNull.Value, m.Code!);

        // One kind at a time, in the order they depend on each other, whatever order the agent sent them in.
        foreach (var entity in Loading.Entities)
        {
            if (entity == "order_document")
            {
                await Transaction(load, sql["block"] + sql["check"]);
                // Each year of movements is a table with its own indexes. One transaction each: all at once would take thousands of locks.
                foreach (var month in await Column(load, sql["months"]))
                    await Scalar(load, "SELECT core.ensure_movement_partition($1::date)", month);
            }
            if (entity == "transfer_document") await Execute(load, sql["asns"]);
            var document = sql.ContainsKey(entity + ".movements");
            var script = sql["block"] + sql[entity] + (document ? sql["replace"] + sql[entity + ".movements"] + sql["post"] : "");
            var done = 0;
            foreach (var block in blocks.GetValueOrDefault(entity) ?? [])
            {
                var clock = Stopwatch.StartNew();
                await Scalar(load, "SELECT set_config('loader.block', $1, false)", block.ToString());
                await Transaction(load, script);
                committed++;
                if (own.Contains("--timings")) Console.WriteLine($"  {entity} {done + 1}: {clock.ElapsedMilliseconds} ms");
                await Scalar(log, "UPDATE sync.sync_run SET batches = $2 WHERE id = $1", runId, committed);
                // Plans made for an empty table are bad ones for a full one: refresh the statistics as it doubles.
                if (BitOperations.IsPow2(++done)) await Execute(load, Analyze(entity));
            }
        }

        // Only now: these need every document. The watermark goes with them, so an interrupted run is read again.
        var last = Stopwatch.StartNew();
        if ((bool)(await Scalar(load, "SELECT EXISTS (SELECT 1 FROM seen_position p WHERE NOT EXISTS (SELECT 1 FROM core.stock_balance_document d WHERE d.site_id = p.site_id AND d.mode = 'OPENING'))"))!)
            await Execute(load, "ANALYZE seen_position");
        await using var transaction = await load.BeginTransactionAsync();
        await Execute(load, sql["finish"]);
        await Execute(load, sql["opening"] + sql["post"]);
        if (own.Contains("--timings")) Console.WriteLine($"  finish: {last.ElapsedMilliseconds} ms");

        await Scalar(load, "UPDATE sync.sync_error SET is_resolved = true, resolved_local = localtimestamp(0) WHERE NOT is_resolved AND run_id IN (SELECT id FROM sync.sync_run WHERE agent_id = $1 AND id <> $2)", agentId, runId);
        foreach (var m in others.Where(m => m.Type == "note"))
            await Scalar(load, "INSERT INTO sync.sync_error (id, run_id, severity, error_kind, entity, source_key, message) VALUES (core.new_id(), $1, $2, $3, $4, $5, $6)",
                runId, m.Severity!, m.Kind!, m.Entity!, (object?)m.Key ?? DBNull.Value, m.Message!);
        foreach (var m in others.Where(m => m is { Type: "end", Watermark: not null }))
            await Scalar(load, """
                INSERT INTO sync.sync_watermark (agent_id, entity, watermark_text, watermark_local) VALUES ($1, $2, $3, $3::timestamp)
                ON CONFLICT (agent_id, entity, source_company) DO UPDATE SET watermark_text = EXCLUDED.watermark_text, watermark_local = EXCLUDED.watermark_local, updated_local = localtimestamp(0)
                WHERE sync_watermark.watermark_text < EXCLUDED.watermark_text
                """, agentId, m.Entity!, m.Watermark!);
        await Scalar(load, """
            UPDATE sync.sync_run r SET finished_local = localtimestamp(0), batches = $2, rows_inserted = c.i, rows_updated = c.u, rows_unchanged = c.n,
                   errors = (SELECT count(*) FROM sync.sync_error e WHERE e.run_id = r.id AND e.severity <> 'INFO'), status = 'SUCCEEDED'
            FROM (SELECT coalesce(sum(inserted), 0) i, coalesce(sum(updated), 0) u, coalesce(sum(unchanged), 0) n FROM counts) c WHERE r.id = $1
            """, runId, committed);
        await Scalar(load, "UPDATE sync.agent SET agent_version = $2, contract_version = $3 WHERE id = $1", agentId, hello.Version!, hello.Contract!);

        await using (var command = new NpgsqlCommand("SELECT entity, sum(inserted)::bigint, sum(updated)::bigint, sum(unchanged)::bigint FROM counts GROUP BY entity ORDER BY min(seq)", load))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            Console.WriteLine($"{"entity",-20}{"new",8}{"changed",9}{"same",8}");
            while (await reader.ReadAsync()) Console.WriteLine($"{reader.GetString(0),-20}{reader.GetInt64(1),8}{reader.GetInt64(2),9}{reader.GetInt64(3),8}");
        }
        await transaction.CommitAsync();
        // PostgreSQL never refreshes a partitioned table's own statistics by itself.
        if (committed > blocks.Count) await Execute(load, "ANALYZE core.stock_movement");
        foreach (var m in others.Where(m => m.Type == "note")) Console.WriteLine($"{m.Severity}: {m.Message}");
        Console.WriteLine($"Run {runId} succeeded: {rows} rows read, {committed} blocks{(watermark is null ? "" : $", changed since {watermark}")}.");
        return 0;
    }
    catch (Exception ex)
    {
        await Scalar(log, "UPDATE sync.sync_run SET status = $3, finished_local = localtimestamp(0), errors = 1, message = $2 WHERE id = $1", runId, ex.Message, committed > 0 ? "PARTIAL" : "FAILED");
        if (committed > 0) throw new InvalidOperationException($"Load stopped after {committed} blocks, which are kept. The next run reads everything again and finishes it: {ex.Message}", ex);
        throw new InvalidOperationException($"Load failed, nothing was changed: {ex.Message}", ex);
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

static string Schema(string source) => "src_" + (source.All(char.IsAsciiLetterOrDigit) ? source.ToLowerInvariant() : throw new ArgumentException("Bad source code."));

static async Task<NpgsqlConnection> Open(NpgsqlDataSource data)
{
    var connection = await data.OpenConnectionAsync();
    await Execute(connection, "SET ROLE intui_loader");   // only the loader's rights, whoever signs in
    return connection;
}

/// <summary>Runs the agent and copies its rows into the staging table, numbered in blocks of one entity and at most blockSize records (a document is never split). Throws unless it ended with "done" and exit code 0.</summary>
static async Task<(long Rows, List<AgentMessage> Others, Dictionary<string, List<int>> Blocks)> Receive(NpgsqlConnection load, string path, string[] arguments, int blockSize)
{
    var start = new ProcessStartInfo(path) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
    foreach (var a in arguments) start.ArgumentList.Add(a);
    start.Environment.Remove("INTUIMETRA_LOADER_DB");   // the agent has no business in the datastore
    using var agent = Process.Start(start)!;
    try
    {
        var errors = agent.StandardError.ReadToEndAsync();
        var others = new List<AgentMessage>();
        var blocks = new Dictionary<string, List<int>>();
        var filled = new Dictionary<string, int>();
        var next = 0;
        long rows = 0;
        await using (var copy = await load.BeginBinaryImportAsync("COPY incoming (block, entity, company, key, data) FROM STDIN (FORMAT BINARY)"))
        {
            while (await agent.StandardOutput.ReadLineAsync() is { } line)
            {
                var message = JsonSerializer.Deserialize<AgentMessage>(line, AgentContract.Json)!;
                if (others.Count == 0 && (message.Type != "hello" || message.Contract != AgentContract.Version))
                    throw new InvalidDataException($"The agent speaks contract {message.Contract ?? "?"}; this loader needs {AgentContract.Version}.");
                if (message.Type != "row") { others.Add(message); continue; }
                var size = Records(message.Data!.Value);
                if (!blocks.TryGetValue(message.Entity!, out var mine)) blocks[message.Entity!] = mine = [];
                if (mine.Count == 0 || filled[message.Entity!] + size > blockSize) { mine.Add(next++); filled[message.Entity!] = 0; }
                filled[message.Entity!] += size;
                rows++;
                await copy.StartRowAsync();
                await copy.WriteAsync(mine[^1], NpgsqlDbType.Integer);
                await copy.WriteAsync(message.Entity!, NpgsqlDbType.Text);
                await copy.WriteAsync(message.Company!, NpgsqlDbType.Text);
                await copy.WriteAsync(message.Key!, NpgsqlDbType.Text);
                await copy.WriteAsync(message.Data!.Value.GetRawText(), NpgsqlDbType.Jsonb);
            }
            await agent.WaitForExitAsync();
            if (agent.ExitCode != 0 || others.LastOrDefault()?.Type != "done")
                throw new InvalidOperationException($"The agent stopped early (exit code {agent.ExitCode}): {(await errors).Trim()}");
            await copy.CompleteAsync();
        }
        return (rows, others, blocks);
    }
    finally { if (!agent.HasExited) agent.Kill(true); }
}

/// <summary>Years (whole ones, from 1 January), a date or "all".</summary>
static string History(string text) => text == "all" ? "all"
    : int.TryParse(text, out var years) && years is > 0 and < 100 ? $"{DateTime.Today.Year - years}-01-01"
    : DateTime.ParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture).ToString("yyyy-MM-dd");

static int Records(JsonElement data) => 1 + (data.TryGetProperty("lines", out var l) ? l.GetArrayLength() : 0) + (data.TryGetProperty("tenders", out var t) ? t.GetArrayLength() : 0);

/// <summary>Load.sql by section. Each starts with a line "--## name".</summary>
static async Task<Dictionary<string, string>> Sections(string schema)
{
    using var reader = new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("Load.sql")!);
    return (await reader.ReadToEndAsync()).ReplaceLineEndings("\n").Replace("{src}", schema).Split("\n--## ").Skip(1).ToDictionary(s => s[..s.IndexOf('\n')], s => s[s.IndexOf('\n')..] + "\n");
}

static string Analyze(string entity) => entity switch
{
    "order_document" => "ANALYZE core.order_document, core.order_document_line, core.order_line_allocation",
    "sales_document" => "ANALYZE core.sales_document, core.sales_document_line, core.sales_tender",
    "receipt_document" or "transfer_document" or "adjustment_document" => $"ANALYZE core.{entity}, core.{entity}_line",
    _ => $"ANALYZE core.{entity}",
};

static async Task<List<string>> Column(NpgsqlConnection connection, string sql)
{
    var values = new List<string>();
    await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 0 };
    await using var reader = await command.ExecuteReaderAsync();
    while (await reader.ReadAsync()) values.Add(reader.GetString(0));
    return values;
}

static async Task Transaction(NpgsqlConnection connection, string sql)
{
    await using var transaction = await connection.BeginTransactionAsync();
    await Execute(connection, sql);
    await transaction.CommitAsync();
}

static async Task Execute(NpgsqlConnection connection, string sql)
{
    await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 0 };
    await command.ExecuteNonQueryAsync();
}

static async Task<object?> Scalar(NpgsqlConnection connection, string sql, params object[] values)
{
    await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 0 };
    foreach (var v in values) command.Parameters.Add(new NpgsqlParameter { Value = v });
    return await command.ExecuteScalarAsync() is var result and not DBNull ? result : null;
}

internal static partial class Loading
{
    /// <summary>What an agent can send, in the order it is loaded. Slips come before the vouchers that receive them (D85), and on hand comes last.</summary>
    public static readonly string[] Entities = ["season", "subsidiary", "site", "employee", "vendor", "product_category", "customer", "style", "product_variant",
        "order_document", "transfer_document", "sales_document", "receipt_document", "adjustment_document", "stock_position"];
}
