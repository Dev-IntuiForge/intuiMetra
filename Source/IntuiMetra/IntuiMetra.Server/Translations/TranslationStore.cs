using IntuiMetra.Server.Auth;
using IntuiMetra.Server.Explore;
using Npgsql;

namespace IntuiMetra.Server.Translations;

/// <summary>
/// The site's words for things (M73, §4.8), in metra.translation, by type: none for general ones, column for the
/// captions of a field. General ones can be in a language, such as es (M76). A source can have several in each, and at most one is the default. Choosing one for a grid, a pivot
/// or an element copies its text there, so changing or deleting it here later doesn't change what was saved.
/// </summary>
public sealed class TranslationStore(ServerSettings settings, Words words)
{
    public const string Column = "column";
    public sealed record Entry(long Id, string? Type, string Source, string? View, string Text, bool IsDefault, DateTime ModifiedLocal, string? ModifiedBy, string? Language);
    /// <summary>A new entry, or the whole of a changed one.</summary>
    public sealed record Change(string? Type, string? Source, string? View, string? Text, bool IsDefault, string? Language = null);

    private const string Fields = "id, type, source, view_name, text, is_default, modified_local, modified_by, language";

    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        return c;
    }

    private static Entry Read(NpgsqlDataReader r) => new(r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
        r.GetString(4), r.GetBoolean(5), r.GetDateTime(6), r.IsDBNull(7) ? null : r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8));

    /// <summary>Every entry of one type; null or blank is the general ones.</summary>
    public IReadOnlyList<Entry> Of(string? type) => Checked(() =>
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand($"SELECT {Fields} FROM metra.translation WHERE type IS NOT DISTINCT FROM $1 ORDER BY source, language NULLS FIRST, view_name NULLS FIRST, is_default DESC, text", c);
        cmd.Parameters.Add(new NpgsqlParameter<string?> { TypedValue = Clean(type), NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Varchar });
        using var r = cmd.ExecuteReader();
        var list = new List<Entry>();
        while (r.Read()) list.Add(Read(r));
        return list;
    });

    /// <summary>Adds an entry, or finds the one already there with the same words. Made the default, it takes over from the one that was.</summary>
    public Entry Add(Change x, string? by) => Checked(() =>
    {
        x = Check(x);
        using var c = Open();
        using var tx = c.BeginTransaction();
        if (x.IsDefault) DropDefault(c, tx, x, 0);
        using var cmd = new NpgsqlCommand($"""
            INSERT INTO metra.translation (type, source, view_name, language, text, is_default, modified_by) VALUES ($1, $2, $3, $4, $5, $6, $7)
            ON CONFLICT (type, language, source, view_name, lower(text))
            DO UPDATE SET is_default = metra.translation.is_default OR EXCLUDED.is_default, modified_by = EXCLUDED.modified_by, modified_local = localtimestamp(0)
            RETURNING {Fields}
            """, c, tx);
        Put(cmd, x, by);
        Entry made;
        using (var r = cmd.ExecuteReader()) { r.Read(); made = Read(r); }
        tx.Commit();
        words.Clear();
        return made;
    });

    public Entry Save(long id, Change x, string? by) => Checked(() =>
    {
        x = Check(x);
        using var c = Open();
        using var tx = c.BeginTransaction();
        if (x.IsDefault) DropDefault(c, tx, x, id);
        using var cmd = new NpgsqlCommand($"""
            UPDATE metra.translation SET type = $1, source = $2, view_name = $3, language = $4, text = $5, is_default = $6, modified_by = $7, modified_local = localtimestamp(0)
            WHERE id = $8 RETURNING {Fields}
            """, c, tx);
        Put(cmd, x, by);
        cmd.Parameters.AddWithValue(id);
        Entry saved;
        using (var r = cmd.ExecuteReader())
            saved = r.Read() ? Read(r) : throw new ExploreService.Problem("It has been deleted. Refresh the list.", 404);
        tx.Commit();
        words.Clear();
        return saved;
    });

    public void Delete(long id) => Checked<object?>(() =>
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("DELETE FROM metra.translation WHERE id = $1", c);
        cmd.Parameters.AddWithValue(id);
        cmd.ExecuteNonQuery();
        words.Clear();
        return null;
    });

    private static void DropDefault(NpgsqlConnection c, NpgsqlTransaction tx, Change x, long except)
    {
        using var cmd = new NpgsqlCommand("""
            UPDATE metra.translation SET is_default = false
            WHERE type IS NOT DISTINCT FROM $1 AND source = $2 AND view_name IS NOT DISTINCT FROM $3 AND language IS NOT DISTINCT FROM $4 AND is_default AND id <> $5
            """, c, tx);
        Words(cmd, x);
        cmd.Parameters.AddWithValue(except);
        cmd.ExecuteNonQuery();
    }

    private static void Words(NpgsqlCommand cmd, Change x)
    {
        foreach (var v in new[] { x.Type, x.Source, x.View, x.Language })
            cmd.Parameters.Add(new NpgsqlParameter<string?> { TypedValue = v, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Varchar });
    }
    private static void Put(NpgsqlCommand cmd, Change x, string? by)
    {
        Words(cmd, x);
        cmd.Parameters.AddWithValue(x.Text!);
        cmd.Parameters.AddWithValue(x.IsDefault);
        cmd.Parameters.Add(new NpgsqlParameter<string?> { TypedValue = by, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Varchar });
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static Change Check(Change x)
    {
        var (type, source, text) = (Clean(x.Type), Clean(x.Source), Clean(x.Text));
        if (type is not (null or Column)) throw new ExploreService.Problem($"There is no type of translation called \u201C{type}\u201D.");
        var column = type == Column;
        if (source is null) throw new ExploreService.Problem(column ? "Enter the field's name." : "Enter the original words.");
        if (text is null) throw new ExploreService.Problem(column ? $"Enter a caption for \u201C{source}\u201D." : "Enter the translation.");
        if (column && source.Length > 63) throw new ExploreService.Problem("A field's name can be up to 63 characters.");
        if (text.Length > (column ? 100 : 500)) throw new ExploreService.Problem($"{(column ? "A caption" : "A translation")} can be up to {(column ? 100 : 500)} characters.");
        if (source.Length > 500) throw new ExploreService.Problem("The original words can be up to 500 characters.");
        var language = column ? null : Clean(x.Language);
        if (language is not null && !System.Text.RegularExpressions.Regex.IsMatch(language, "^[a-z]{2}(-[A-Z]{2})?$")) throw new ExploreService.Problem("A language is a code such as es, or es-MX.");
        return new(type, source, column ? Clean(x.View) : null, text, x.IsDefault, language);
    }

    private static T Checked<T>(Func<T> work)
    {
        try { return work(); }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn or PostgresErrorCodes.InsufficientPrivilege)
        { throw new ExploreService.Problem("The translations table isn't in this database yet, or is an older one. Run Database/translations.sql, then try again.", 503); }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        { throw new ExploreService.Problem("That one is there already.", 409); }
    }
}

/// <summary>For the Translations screen and the caption menus: IntuiMetra Central only, a signed-in ADMIN or DESIGNER (PortGate).</summary>
public static class TranslationApi
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/translations");
        static IResult Do(Func<object?> action)
        {
            try { return action() is { } v ? Results.Ok(v) : Results.NoContent(); }
            catch (ExploreService.Problem p) { return Results.Json(new { error = p.Message }, statusCode: p.Status); }
        }
        g.MapGet("", (string? type, TranslationStore store) => Do(() => store.Of(type)));
        g.MapPost("", (TranslationStore.Change x, HttpContext http, TranslationStore store, UserStore users) => Do(() => store.Add(x, Session.User(http, users)?.Login)));
        g.MapPut("/{id:long}", (long id, TranslationStore.Change x, HttpContext http, TranslationStore store, UserStore users) => Do(() => store.Save(id, x, Session.User(http, users)?.Login)));
        g.MapDelete("/{id:long}", (long id, TranslationStore store) => Do(() => { store.Delete(id); return null; }));
    }
}
