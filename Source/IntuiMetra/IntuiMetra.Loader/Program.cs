using System.Diagnostics;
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
    try
    {
        var watermark = full ? null : (string?)await Scalar(log, "SELECT CASE WHEN count(*) = 4 THEN min(watermark_text) END FROM sync.sync_watermark WHERE agent_id = $1 AND entity IN ('sales_document', 'receipt_document', 'transfer_document', 'adjustment_document')", agentId);   // the oldest; one missing means it was never read
        await using var transaction = await load.BeginTransactionAsync();
        await Execute(load, """
            CREATE TEMP TABLE incoming (seq bigint, entity text, company text, key text, data jsonb) ON COMMIT DROP;
            CREATE TEMP TABLE counts (entity text, inserted bigint, updated bigint, unchanged bigint) ON COMMIT DROP;
            """);

        var (rows, others) = await Receive(load, agentPath, watermark is null ? agentArgs : [.. agentArgs, "--since", watermark]);
        var hello = others[0];
        if (hello.Source != source) throw new InvalidOperationException($"The agent reads {hello.Source}, not {source}.");

        await Execute(load, "ANALYZE incoming");
        foreach (var m in others.Where(m => m.Type == "lookup"))
            await Scalar(load, $"INSERT INTO {Schema(source)}.lookup_map (lookup_table, source_company, source_code, source_text, lookup_code) VALUES ($1, $2, $3, $4, $5) ON CONFLICT DO NOTHING",
                m.Entity!, m.Company ?? "", m.Key!, (object?)m.Text ?? DBNull.Value, m.Code!);

        await Scalar(load, "SELECT set_config('loader.source', (SELECT id::text FROM core.source_system WHERE code = $1), true) || set_config('loader.run', $2, true)", source, runId);
        using (var reader = new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("Load.sql")!))
            await Execute(load, (await reader.ReadToEndAsync()).Replace("{src}", Schema(source)));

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
            UPDATE sync.sync_run r SET finished_local = localtimestamp(0), batches = 1, rows_inserted = c.i, rows_updated = c.u, rows_unchanged = c.n,
                   errors = (SELECT count(*) FROM sync.sync_error e WHERE e.run_id = r.id AND e.severity <> 'INFO'), status = 'SUCCEEDED'
            FROM (SELECT coalesce(sum(inserted), 0) i, coalesce(sum(updated), 0) u, coalesce(sum(unchanged), 0) n FROM counts) c WHERE r.id = $1
            """, runId);
        await Scalar(load, "UPDATE sync.agent SET agent_version = $2, contract_version = $3 WHERE id = $1", agentId, hello.Version!, hello.Contract!);

        await using (var command = new NpgsqlCommand("SELECT entity, inserted, updated, unchanged FROM counts", load))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            Console.WriteLine($"{"entity",-20}{"new",8}{"changed",9}{"same",8}");
            while (await reader.ReadAsync()) Console.WriteLine($"{reader.GetString(0),-20}{reader.GetInt64(1),8}{reader.GetInt64(2),9}{reader.GetInt64(3),8}");
        }
        await transaction.CommitAsync();
        foreach (var m in others.Where(m => m.Type == "note")) Console.WriteLine($"{m.Severity}: {m.Message}");
        Console.WriteLine($"Run {runId} succeeded: {rows} rows read{(watermark is null ? "" : $", changed since {watermark}")}.");
        return 0;
    }
    catch (Exception ex)
    {
        await Scalar(log, "UPDATE sync.sync_run SET status = 'FAILED', finished_local = localtimestamp(0), errors = 1, message = $2 WHERE id = $1", runId, ex.Message);
        throw;
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Load failed, nothing was changed: {ex.Message}");
    return 1;
}

static string Schema(string source) => "src_" + (source.All(char.IsAsciiLetterOrDigit) ? source.ToLowerInvariant() : throw new ArgumentException("Bad source code."));

static async Task<NpgsqlConnection> Open(NpgsqlDataSource data)
{
    var connection = await data.OpenConnectionAsync();
    await Execute(connection, "SET ROLE intui_loader");   // only the loader's rights, whoever signs in
    return connection;
}

/// <summary>Runs the agent and copies its rows into the staging table. Throws unless it ended with "done" and exit code 0.</summary>
static async Task<(long Rows, List<AgentMessage> Others)> Receive(NpgsqlConnection load, string path, string[] arguments)
{
    var start = new ProcessStartInfo(path) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false) };
    foreach (var a in arguments) start.ArgumentList.Add(a);
    start.Environment.Remove("INTUIMETRA_LOADER_DB");   // the agent has no business in the datastore
    using var agent = Process.Start(start)!;
    try
    {
        var errors = agent.StandardError.ReadToEndAsync();
        var others = new List<AgentMessage>();
        long rows = 0;
        await using (var copy = await load.BeginBinaryImportAsync("COPY incoming (seq, entity, company, key, data) FROM STDIN (FORMAT BINARY)"))
        {
            while (await agent.StandardOutput.ReadLineAsync() is { } line)
            {
                var message = JsonSerializer.Deserialize<AgentMessage>(line, AgentContract.Json)!;
                if (others.Count == 0 && (message.Type != "hello" || message.Contract != AgentContract.Version))
                    throw new InvalidDataException($"The agent speaks contract {message.Contract ?? "?"}; this loader needs {AgentContract.Version}.");
                if (message.Type != "row") { others.Add(message); continue; }
                await copy.StartRowAsync();
                await copy.WriteAsync(rows++, NpgsqlDbType.Bigint);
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
        return (rows, others);
    }
    finally { if (!agent.HasExited) agent.Kill(true); }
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
