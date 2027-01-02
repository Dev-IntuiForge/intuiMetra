using System.Text.Json;
using IntuiMetra.Server.Storage;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace IntuiMetra.Server.Pages;

/// <summary>
/// The IntuiMetra viewer shell (M33): three linked dropdowns in one slim top bar
/// (category, subcategory, view) above one viewer-only dashboard area, so the dashboard keeps
/// the whole page. A Custom View's folder is read as "Category/Subcategory". Nothing loads
/// until a view is chosen, unless the URL names one (/view/{code}).
/// Views: those the signed-in user may see, or published ones for the public PC session (M45);
/// none for an anonymous browser when sign-in is required.
/// </summary>
public sealed class IndexModel(CustomViewStore store, IConfiguration config, IntuiMetra.Server.Auth.UserStore users) : PageModel
{
    /// <summary>RefreshMode/RefreshMinutes drive automatic refresh in the viewer (M36).</summary>
    public sealed record Entry(string Code, string Name, string Category, string Subcategory, string RefreshMode, int? RefreshMinutes);

    /// <summary>Automatic refreshes of one view are at least this far apart (M36 safeguard).</summary>
    public int MinRefreshSeconds => Math.Max(5, config.GetValue("IntuiMetra:MinRefreshSeconds", 30));

    public IReadOnlyList<Entry> Views { get; private set; } = [];
    public Entry? Current { get; private set; }
    /// <summary>Signed out where sign-in is needed: the sign-in screen shows, and no views.</summary>
    public bool Blocked { get; private set; }
    public string ViewsJson => JsonSerializer.Serialize(Views, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public void OnGet(string? code)
    {
        var user = IntuiMetra.Server.Auth.Session.User(HttpContext, users);
        var blocked = Blocked = IntuiMetra.Server.Auth.Session.Blocked(HttpContext, users);
        // Dashboards only: Explore views are IntuiMetra Central's (M48), opened in Explore.
        Views = (blocked ? [] : store.VisibleTo(user).Where(v => !v.IsExplore)).Select(v =>
        {
            var parts = (v.Folder ?? "").Split('/', 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            return new Entry(v.Code, v.Name, parts.ElementAtOrDefault(0) ?? IntuiMetra.Server.Translations.Words.T("General"), parts.ElementAtOrDefault(1) ?? "", v.RefreshMode, v.RefreshMinutes);
        }).OrderBy(e => e.Category).ThenBy(e => e.Subcategory).ThenBy(e => e.Name).ToList();
        Current = code is null ? null : Views.FirstOrDefault(v => string.Equals(v.Code, code, StringComparison.OrdinalIgnoreCase));
        if (code is not null && Current is null) Response.StatusCode = 404;
    }
}
