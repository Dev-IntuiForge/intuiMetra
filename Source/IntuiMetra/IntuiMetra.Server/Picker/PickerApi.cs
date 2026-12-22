using IntuiMetra.Server.Auth;
using IntuiMetra.Server.Explore;

namespace IntuiMetra.Server.Picker;

/// <summary>The field picker's API (M54, §4.10): IntuiMetra Central only, for a signed-in ADMIN or DESIGNER (PortGate).</summary>
public static class PickerApi
{
    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/picker");
        static IResult Do(Func<object?> action)
        {
            try { return action() is { } v ? Results.Ok(v) : Results.NoContent(); }
            catch (ExploreService.Problem p) { return Results.Json(new { error = p.Message }, statusCode: p.Status); }
        }

        g.MapGet("/queries", (PickerService picker) => Do(picker.Queries));
        g.MapPut("/captions", (PickerService.NewCaption[] captions, HttpContext http, PickerService picker, UserStore users) => Do(() =>
        {
            picker.SaveCaptions(captions, Session.User(http, users)?.Login);
            return null;
        }));
    }
}
