using System.Globalization;
using IntuiMetra.Agent.RP9;
using IntuiMetra.Agents.Contract;

// IntuiMetra.Agent.RP9: reads Retail Pro 9 (Oracle, CMS schema) and writes canonical records to
// standard output (AgentContract). Started by IntuiMetra.Loader; it never writes to Retail Pro.
//   INTUIMETRA_RP9_DB     Oracle connection string (never on the command line)
//   --subsidiaries 1,2    the RP9 subsidiaries to read (required)
//   --since <timestamp>   documents modified from then; without it, every document
//   --from <date>         no documents created before it (D87)
try
{
    var connection = Environment.GetEnvironmentVariable("INTUIMETRA_RP9_DB")
        ?? throw new InvalidOperationException("INTUIMETRA_RP9_DB is not set.");
    var subsidiaries = (Option("--subsidiaries") ?? throw new InvalidOperationException("--subsidiaries is required."))
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
    DateTime? from = Option("--from") is { } day ? DateTime.Parse(day, CultureInfo.InvariantCulture) : null;
    DateTime? since = Option("--since") is { } text ? DateTime.Parse(text, CultureInfo.InvariantCulture) : null;

    using var source = new Rp9Source(connection);
    using var writer = new AgentWriter();
    writer.Hello("RP9", "RP9", typeof(Rp9Extract).Assembly.GetName().Version!.ToString(3));
    new Rp9Extract(source, writer, subsidiaries, since, from).Run();
    writer.Done();
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

string? Option(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}
