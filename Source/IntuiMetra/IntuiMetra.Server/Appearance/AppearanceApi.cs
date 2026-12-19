namespace IntuiMetra.Server.Appearance;

/// <summary>
/// Appearance endpoints (M38): Central's Options read and save the settings through the
/// management API; pages load the site's custom CSS from /appearance/{viewer|designer}.css.
/// </summary>
public static class AppearanceApi
{
    public sealed record AppearanceRequest(string? ViewerTheme, string? DesignerTheme, string? ViewerCss, string? DesignerCss);

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/manage/appearance", (AppearanceStore store, ThemeCatalog themes) =>
        {
            var s = store.Get();
            return Results.Ok(new
            {
                s.ViewerTheme, s.DesignerTheme, s.ViewerCss, s.DesignerCss, s.ModifiedLocal,
                StandardTheme = ThemeCatalog.Standard,
                Themes = themes.Themes.Select(t => new { t.Id, t.Label, t.Dark }),
            });
        });

        app.MapPut("/api/manage/appearance", (AppearanceRequest req, AppearanceStore store, ThemeCatalog themes) =>
        {
            var viewerTheme = req.ViewerTheme ?? ThemeCatalog.Standard;
            var designerTheme = req.DesignerTheme ?? ThemeCatalog.Standard;
            foreach (var t in new[] { viewerTheme, designerTheme })
                if (themes.Find(t) is null) return Results.BadRequest($"Unknown theme '{t}'");
            var viewerCss = (req.ViewerCss ?? "").Trim();
            var designerCss = (req.DesignerCss ?? "").Trim();
            if (viewerCss.Length > AppearanceStore.MaxCssLength || designerCss.Length > AppearanceStore.MaxCssLength)
                return Results.BadRequest($"Custom CSS is limited to {AppearanceStore.MaxCssLength / 1024} KB");
            store.Save(new AppearanceSettings(themes.Find(viewerTheme)!.Id, themes.Find(designerTheme)!.Id, viewerCss, designerCss, null));
            app.Logger.LogInformation("Appearance saved: viewer {Viewer}, designer {Designer}, custom CSS {ViewerCss} + {DesignerCss} characters",
                viewerTheme, designerTheme, viewerCss.Length, designerCss.Length);
            return Results.NoContent();
        });

        // The loading image (M38): GET tells Central whether the site has its own; PUT takes the
        // file as the request body; DELETE goes back to the spinning IntuiMetra mark.
        app.MapGet("/api/manage/appearance/spinner", (AppearanceStore store) =>
            Results.Ok(new { custom = store.Spinner() is not null, url = store.SpinnerUrl }));

        app.MapPut("/api/manage/appearance/spinner", async (HttpRequest request, AppearanceStore store) =>
        {
            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body);
            if (body.Length == 0) return Results.BadRequest("No image was sent");
            if (body.Length > AppearanceStore.MaxImageBytes) return Results.BadRequest($"The image is limited to {AppearanceStore.MaxImageBytes / 1024} KB");
            var data = body.ToArray();
            if (AppearanceStore.ImageType(data) is not { } type) return Results.BadRequest("Use a GIF, PNG or WebP image");
            store.SaveSpinner(type, data);
            app.Logger.LogInformation("Loading image replaced: {Type}, {Bytes} bytes", type, data.Length);
            return Results.NoContent();
        });

        app.MapDelete("/api/manage/appearance/spinner", (AppearanceStore store) =>
        {
            store.SaveSpinner(null, null);
            app.Logger.LogInformation("Loading image back to the standard IntuiMetra spinner");
            return Results.NoContent();
        });

        app.MapGet("/appearance/spinner", (HttpContext http, AppearanceStore store) =>
        {
            if (store.Spinner() is not { } s) return Results.Redirect(AppearanceStore.StandardSpinner);
            http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(s.Data, s.ContentType);
        });

        // The site's custom CSS, served after DevExpress's and IntuiMetra's own style sheets.
        // Links carry ?v=<version>, so the file can be cached until the next save.
        app.MapGet("/appearance/{surface}.css", (string surface, HttpContext http, AppearanceStore store) =>
        {
            if (!Enum.TryParse<Surface>(surface, ignoreCase: true, out var s)) return Results.NotFound();
            http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return Results.Text(store.Get().Css(s), "text/css; charset=utf-8");
        });
    }
}
