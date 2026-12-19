using Microsoft.AspNetCore.Mvc.RazorPages;

namespace IntuiMetra.Server.Pages;

public sealed class DesignModel : PageModel
{
    public string Code { get; private set; } = "";
    public void OnGet(string code) => Code = code;
}
