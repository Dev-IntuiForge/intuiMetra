using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace IntuiMetra.Agents.Contract;

/// <summary>
/// The data agent contract (O-M8). An agent is a separate process: the loader starts it and
/// reads one JSON message per line from its standard output. Standard error is for diagnostics.
///
///   hello   agent, source, version, contract: always first
///   lookup  a default mapping from a source code to a core lookup code (never replaces the site's own)
///   row     entity, company, key, data: one canonical record; a document carries its lines inside
///   end     entity, watermark: every changed row of the entity has been sent
///   note    severity, kind, entity, key, message: something a person should know (sync.sync_error)
///   done    always last. Without it, or with a non-zero exit code, the loader commits nothing
/// </summary>
public static class AgentContract
{
    public const string Version = "1";

    public static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };
}

public sealed record AgentMessage
{
    public string Type { get; init; } = "";
    public string? Agent { get; init; }
    public string? Source { get; init; }
    public string? Version { get; init; }
    public string? Contract { get; init; }
    public string? Entity { get; init; }
    public string? Company { get; init; }
    public string? Key { get; init; }
    public string? Code { get; init; }
    public string? Text { get; init; }
    public string? Severity { get; init; }
    public string? Kind { get; init; }
    public string? Message { get; init; }
    public string? Watermark { get; init; }
    public JsonElement? Data { get; init; }
}

public sealed class AgentWriter : IDisposable
{
    private readonly StreamWriter _out = new(Console.OpenStandardOutput(), new UTF8Encoding(false), 1 << 16) { NewLine = "\n" };

    public void Hello(string agent, string source, string version) =>
        Write(new { type = "hello", agent, source, version, contract = AgentContract.Version });

    public void Lookup(string table, string sourceCode, string coreCode, string? text = null, string company = "") =>
        Write(new { type = "lookup", entity = table, company, key = sourceCode, code = coreCode, text });

    public void Row(string entity, string company, string key, IReadOnlyDictionary<string, object?> data) =>
        Write(new { type = "row", entity, company, key, data });

    public void End(string entity, string? watermark = null) => Write(new { type = "end", entity, watermark });

    /// <summary>The first 100 of a kind are sent, then only counted: decades of data can hold any number of them.</summary>
    public void Note(string severity, string kind, string entity, string? key, string message)
    {
        var sent = _notes[(severity, kind, entity)] = _notes.GetValueOrDefault((severity, kind, entity)) + 1;
        if (sent <= MaxNotes) Write(new { type = "note", severity, kind, entity, key, message });
    }

    private const int MaxNotes = 100;
    private readonly Dictionary<(string Severity, string Kind, string Entity), int> _notes = [];

    public void Done()
    {
        foreach (var ((severity, kind, entity), count) in _notes.Where(n => n.Value > MaxNotes))
            Write(new { type = "note", severity, kind, entity, message = $"{count - MaxNotes} more like the {MaxNotes} listed ({kind})." });
        Write(new { type = "done" });
        _out.Flush();
    }

    private void Write(object message) => _out.WriteLine(JsonSerializer.Serialize(message, AgentContract.Json));

    public void Dispose() => _out.Dispose();
}
