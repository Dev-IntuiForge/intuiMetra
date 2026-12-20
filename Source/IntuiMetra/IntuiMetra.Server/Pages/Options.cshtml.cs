using IntuiMetra.Server.Storage;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace IntuiMetra.Server.Pages;

/// <summary>Options (M39). The preview shows ?view=CODE if it's published, else the first published view.</summary>
public sealed class OptionsModel(CustomViewStore store) : PageModel
{
    public string? PreviewCode { get; private set; }

    public void OnGet(string? view)
    {
        var published = store.List(publishedOnly: true).Where(v => !v.IsExplore).ToList();
        PreviewCode = published.FirstOrDefault(v => string.Equals(v.Code, view, StringComparison.OrdinalIgnoreCase))?.Code
                      ?? published.FirstOrDefault()?.Code;
    }
}
