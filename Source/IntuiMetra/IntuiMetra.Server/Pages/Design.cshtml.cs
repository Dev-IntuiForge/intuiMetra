using IntuiMetra.Server.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace IntuiMetra.Server.Pages;

public sealed class DesignModel(CustomViewStore store) : PageModel
{
    public CustomViewInfo View { get; private set; } = null!;
    /// <summary>What the designer loads. A new view isn't stored until it's saved, so its name stands in:
    /// the storage answers an unknown one with the new-dashboard template, titled with it.</summary>
    public string DashboardId => View.Code.Length > 0 ? View.Code : View.Name;

    public IActionResult OnGet(string? code)
    {
        // No code: a new Custom View, named and stored when it's first saved.
        if (string.IsNullOrEmpty(code)) { View = new CustomViewInfo("", IntuiMetra.Server.Dashboards.NewDashboard.Name, null, [], DateTime.Now); return Page(); }
        if (store.Get(code) is not { } view) return NotFound();
        if (view.IsExplore) return Redirect("/explore?code=" + Uri.EscapeDataString(view.Code));   // M48
        View = view;
        return Page();
    }
}
