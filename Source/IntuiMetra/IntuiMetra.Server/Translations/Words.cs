using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IntuiMetra.Server.Auth;
using Npgsql;

namespace IntuiMetra.Server.Translations;

/// <summary>
/// IntuiMetra's own wording in the reader's language (M77, §4.8), from the general translations. The English text is
/// the key: <c>T($"Signed in as {name}")</c> looks up "Signed in as {0}", as Tools\Wording lists it. Anything without a
/// translation stays in English.
/// <para>The language is the request's <see cref="CultureInfo.CurrentUICulture"/>, which DevExpress's own words follow
/// too: the user's, else the site's, else English. <see cref="CultureInfo.CurrentCulture"/> is never changed: it
/// decides the currency, and a dashboard's dollars would turn into euros. Browsers only so far: IntuiMetra Central, the
/// schedule and the logs are in English.</para>
/// </summary>
public sealed partial class Words(ServerSettings settings, ILogger<Words> log)
{
    public const string English = "en", SiteKey = "language";
    public sealed record Language(string Code, string Name);

    /// <summary>By language: its words, and a stamp that changes when they do.</summary>
    private sealed record Loaded(Dictionary<string, (Dictionary<string, string> Words, string Stamp)> By, string? Site, DateTime At);
    private volatile Loaded? _loaded;
    private static Words? _the;

    private Loaded Now()
    {
        if (_loaded is { } l && DateTime.Now - l.At < TimeSpan.FromMinutes(1)) return l;
        try
        {
            using var c = new NpgsqlConnection(settings.MetadataConnection);
            c.Open();
            var by = new Dictionary<string, Dictionary<string, string>>();
            using (var cmd = new NpgsqlCommand("SELECT language, source, text FROM metra.translation WHERE type IS NULL AND is_default AND language IS NOT NULL ORDER BY language, source", c))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                {
                    if (!by.TryGetValue(r.GetString(0), out var words)) by[r.GetString(0)] = words = [];
                    words[r.GetString(1)] = r.GetString(2);
                }
            // es-MX: its own words over those of es.
            foreach (var (code, words) in by.Where(x => x.Key.Contains('-')).ToList())
                foreach (var (source, text) in by.GetValueOrDefault(code[..2]) ?? []) words.TryAdd(source, text);
            using var site = new NpgsqlCommand("SELECT value FROM metra.app_setting WHERE key = $1", c) { Parameters = { new() { Value = SiteKey } } };
            return _loaded = new(by.ToDictionary(x => x.Key, x => (x.Value, Stamp(x.Value))), site.ExecuteScalar() as string, DateTime.Now);
        }
        // translations.sql hasn't been run here: English.
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn)
        {
            log.LogWarning("No translations in this database: {Reason}", ex.MessageText);
            return _loaded = new([], null, DateTime.Now);
        }
    }

    private static string Stamp(Dictionary<string, string> words) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', words.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + '\t' + x.Value)))))[..12];

    /// <summary>After a translation or the site's language changes.</summary>
    public void Clear() => _loaded = null;

    /// <summary>English, and those with translations, each by its own name.</summary>
    public IReadOnlyList<Language> Languages =>
        [.. Now().By.Keys.Append(English).Distinct().Select(c => new Language(c, Named(c))).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)];
    private static string Named(string code) => new CultureInfo(code).NativeName is var n ? char.ToUpper(n[0]) + n[1..] : code;

    /// <summary>The site's language, for everyone who hasn't chosen one.</summary>
    public string Site => Usable(Now().Site) ?? English;

    /// <summary>A language as chosen: null for none. Refuses one there are no translations for.</summary>
    public string? Chosen(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : Usable(code.Trim()) ?? throw new UserAdmin.Refused("There are no translations for that language.");
    private string? Usable(string? code) => code == English || code is not null && Now().By.ContainsKey(code) ? code : null;

    public void SetSite(string? code)
    {
        code = Chosen(code) ?? English;
        using var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        using var cmd = new NpgsqlCommand("INSERT INTO metra.app_setting (key, value, modified_local) VALUES ($1, $2, now()) ON CONFLICT (key) DO UPDATE SET value = excluded.value, modified_local = excluded.modified_local", c)
            { Parameters = { new() { Value = SiteKey }, new() { Value = code } } };
        cmd.ExecuteNonQuery();
        Clear();
    }

    // ---- the words ----

    /// <summary>Plain text, kept apart so that <c>$"…"</c> goes to the other <c>T</c> with its values still separate.</summary>
    public readonly record struct Plain(string Text)
    {
        public static implicit operator Plain(string s) => new(s);
        public static implicit operator Plain(FormattableString s) => throw new NotSupportedException();
    }

    public static string T(Plain text) => Find(text.Text) ?? text.Text;

    /// <summary>One English word, two meanings: TIn("button", "Set") looks up "Set [button]".</summary>
    public static string TIn(string where, string text) => Find($"{text} [{where}]") ?? text;

    public static string T(FormattableString text)
    {
        var n = 0;
        return Find(Hole().Replace(text.Format.Replace("{{", "{").Replace("}}", "}"), _ => $"{{{n++}}}")) is not { } found ? text.ToString()
            // Each value keeps the format it has in the English.
            : Hole().Replace(found, m => int.Parse(m.Groups[1].Value) is var i && i < n ? Value(text, i) : m.Value);
    }
    private static string Value(FormattableString text, int at)
    {
        var hole = Hole().Matches(text.Format)[at];
        return string.Format(CultureInfo.CurrentCulture, "{0" + hole.Groups[2].Value + "}", text.GetArgument(int.Parse(hole.Groups[1].Value)));
    }

    /// <summary>A message already made in English, somewhere with no reader (the licence check): <paramref name="forms"/>
    /// are the texts with values it can be. Anything else, such as the Licence Server's own words, stays as it is.</summary>
    public static string Made(string message, params string[] forms)
    {
        if (Find(message) is { } found) return found;
        foreach (var form in forms)
            if (Find(form) is { } text && Regex.Match(message, "^" + Regex.Replace(Regex.Escape(form), @"\\\{\d+}", "(.+)") + "$") is { Success: true } m)
                return Hole().Replace(text, h => m.Groups[int.Parse(h.Groups[1].Value) + 1].Value);
        return message;
    }

    private static string? Find(string text) =>
        CultureInfo.CurrentUICulture.Name is var code && code != English && _the is { } w && w.Now().By.TryGetValue(code, out var l)
            ? l.Words.GetValueOrDefault(Spaces().Replace(text, " ").Trim()) : null;

    [GeneratedRegex(@"\{(\d+)([^{}]*)\}")] private static partial Regex Hole();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    /// <summary>A date for people, the month as a word: 26 Dec 2026.</summary>
    public static string Day(DateOnly d) => d.ToString("d MMM yyyy", CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == English ? CultureInfo.InvariantCulture : CultureInfo.CurrentUICulture);

    // ---- pages ----

    /// <summary>The request's language code, for a page's lang.</summary>
    public static string Code => CultureInfo.CurrentUICulture.Name;

    /// <summary>The page's words as a script, or null in English. Its address changes when the words do.</summary>
    public string? Script => Now().By.TryGetValue(Code, out var l) ? $"/words/{Code}.js?v={l.Stamp}" : null;

    /// <summary>After sign-in and the port check, before anything that answers in words.</summary>
    public static void Use(WebApplication app)
    {
        _the = app.Services.GetRequiredService<Words>();
        // Whatever Windows is in: English unless the reader has another language.
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = new(English);
        app.Use(async (http, next) =>
        {
            if (!Session.IsCentral(http))
                CultureInfo.CurrentUICulture = new(_the.Usable(Session.User(http, http.RequestServices.GetRequiredService<UserStore>())?.Language) ?? _the.Site);
            await next(http);
        });
    }

    public static void Map(WebApplication app)
    {
        app.MapGet("/words/{code}.js", (string code, string? v, HttpContext http, Words words) =>
        {
            if (!words.Now().By.TryGetValue(code, out var l)) return Results.NotFound();
            http.Response.Headers.CacheControl = v == l.Stamp ? "private, max-age=31536000, immutable" : "no-cache";
            return Results.Text("window.imWords = " + JsonSerializer.Serialize(l.Words) + ";", "text/javascript", Encoding.UTF8);
        });
    }
}
