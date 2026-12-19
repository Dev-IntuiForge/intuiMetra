using IntuiMetra.Server.Storage;
using Npgsql;

namespace IntuiMetra.Server.Appearance;

/// <summary>The viewer's or the designer's look (M38).</summary>
public enum Surface { Viewer, Designer }

/// <summary>The site's appearance settings: a theme and custom CSS each for the viewer and the designer.</summary>
public sealed record AppearanceSettings(string ViewerTheme, string DesignerTheme, string ViewerCss, string DesignerCss, DateTime? ModifiedLocal)
{
    public string Theme(Surface s) => s == Surface.Viewer ? ViewerTheme : DesignerTheme;
    public string Css(Surface s) => s == Surface.Viewer ? ViewerCss : DesignerCss;
}

/// <summary>An image the site uploaded, such as its loading image.</summary>
public sealed record SiteImage(string ContentType, byte[] Data, DateTime ModifiedLocal);

/// <summary>
/// Reads and saves the appearance settings in metra.app_setting. Every page asks for them,
/// so they're kept in memory and re-read only after a save.
/// </summary>
public sealed class AppearanceStore(ServerSettings settings, ThemeCatalog themes)
{
    public const int MaxCssLength = 64 * 1024;
    private static readonly string[] Keys = ["viewer.theme", "designer.theme", "viewer.css", "designer.css"];
    public const int MaxImageBytes = 1024 * 1024;
    public const string StandardSpinner = "/img/intuimetra-spinner.gif";
    private AppearanceSettings? _cached;
    private SiteImage? _spinner;
    private bool _spinnerRead;
    private readonly object _gate = new();

    public AppearanceSettings Get()
    {
        lock (_gate)
            return _cached ??= Read();
    }

    /// <summary>A version for cache-busting the custom CSS links: changes with every save.</summary>
    public string Version => (Get().ModifiedLocal?.Ticks ?? 0).ToString("x");

    public void Save(AppearanceSettings value)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        void Put(string key, string v, string standard)
        {
            // The standard value is stored as no row, so a later change of standard reaches this site.
            using var cmd = new NpgsqlCommand(v == standard
                ? "DELETE FROM metra.app_setting WHERE key = @k"
                : """
                  INSERT INTO metra.app_setting (key, value, modified_local) VALUES (@k, @v, now())
                  ON CONFLICT (key) DO UPDATE SET value = excluded.value, modified_local = excluded.modified_local
                  """, c, tx);
            cmd.Parameters.AddWithValue("k", key);
            cmd.Parameters.AddWithValue("v", v);
            cmd.ExecuteNonQuery();
        }
        Put("viewer.theme", value.ViewerTheme, ThemeCatalog.Standard);
        Put("designer.theme", value.DesignerTheme, ThemeCatalog.Standard);
        Put("viewer.css", value.ViewerCss, "");
        Put("designer.css", value.DesignerCss, "");
        // Touch a marker row so the version changes even when every value went back to standard.
        using (var mark = new NpgsqlCommand("""
            INSERT INTO metra.app_setting (key, value, modified_local) VALUES ('appearance.saved', '', now())
            ON CONFLICT (key) DO UPDATE SET modified_local = excluded.modified_local
            """, c, tx))
            mark.ExecuteNonQuery();
        tx.Commit();
        lock (_gate) _cached = null;
    }

    /// <summary>The site's loading image, or null for the standard spinning IntuiMetra mark.</summary>
    public SiteImage? Spinner()
    {
        lock (_gate)
        {
            if (_spinnerRead) return _spinner;
            using var c = Open();
            using var cmd = new NpgsqlCommand("SELECT content_type, data, modified_local FROM metra.app_asset WHERE key = 'spinner'", c);
            using var r = cmd.ExecuteReader();
            _spinner = r.Read() ? new SiteImage(r.GetString(0), (byte[])r[1], r.GetDateTime(2)) : null;
            _spinnerRead = true;
            return _spinner;
        }
    }

    /// <summary>Where pages load the loading image from: the site's, versioned, or the standard one.</summary>
    public string SpinnerUrl => Spinner() is { } s ? $"/appearance/spinner?v={s.ModifiedLocal.Ticks:x}" : StandardSpinner;

    /// <summary>Replaces the loading image; null goes back to the standard one.</summary>
    public void SaveSpinner(string? contentType, byte[]? data)
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand(data is null
            ? "DELETE FROM metra.app_asset WHERE key = 'spinner'"
            : """
              INSERT INTO metra.app_asset (key, content_type, data, modified_local) VALUES ('spinner', @t, @d, now())
              ON CONFLICT (key) DO UPDATE SET content_type = excluded.content_type, data = excluded.data, modified_local = excluded.modified_local
              """, c);
        if (data is not null)
        {
            cmd.Parameters.AddWithValue("t", contentType!);
            cmd.Parameters.AddWithValue("d", data);
        }
        cmd.ExecuteNonQuery();
        lock (_gate) { _spinner = null; _spinnerRead = false; }
    }

    /// <summary>The image type from the file's first bytes: GIF, PNG or WebP only. SVG is refused,
    /// because an SVG opened on its own runs script on the server's site.</summary>
    public static string? ImageType(ReadOnlySpan<byte> b) =>
        b.Length >= 6 && b[..6].SequenceEqual("GIF87a"u8) || b.Length >= 6 && b[..6].SequenceEqual("GIF89a"u8) ? "image/gif"
        : b.Length >= 8 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) ? "image/png"
        : b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8) ? "image/webp"
        : null;

    private AppearanceSettings Read()
    {
        using var c = Open();
        using var cmd = new NpgsqlCommand("SELECT key, value, modified_local FROM metra.app_setting WHERE key = ANY(@k)", c);
        cmd.Parameters.AddWithValue("k", Keys.Append("appearance.saved").ToArray());
        var values = new Dictionary<string, string>();
        DateTime? modified = null;
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                values[r.GetString(0)] = r.GetString(1);
                var m = r.GetDateTime(2);
                if (modified is null || m > modified) modified = m;
            }
        // A theme the installed DevExpress no longer has falls back to the standard one.
        return new AppearanceSettings(
            themes.Resolve(values.GetValueOrDefault("viewer.theme")).Id,
            themes.Resolve(values.GetValueOrDefault("designer.theme")).Id,
            values.GetValueOrDefault("viewer.css", ""),
            values.GetValueOrDefault("designer.css", ""),
            modified);
    }

    private NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(settings.MetadataConnection);
        c.Open();
        return c;
    }
}
