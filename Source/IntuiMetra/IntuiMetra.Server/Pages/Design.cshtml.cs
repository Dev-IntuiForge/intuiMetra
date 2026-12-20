using IntuiMetra.Server.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace IntuiMetra.Server.Pages;

public sealed class DesignModel(CustomViewStore store) : PageModel
{
    public CustomViewInfo View { get; private set; } = null!;

    public IActionResult OnGet(string code)
    {
        if (store.Get(code) is not { } view) return NotFound();
        if (view.IsExplore) return Redirect("/explore?code=" + Uri.EscapeDataString(view.Code));   // M48
        View = view;
        return Page();
    }
}
