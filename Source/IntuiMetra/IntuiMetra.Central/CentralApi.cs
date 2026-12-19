using System.Net.Http.Json;

namespace IntuiMetra.Central;

public sealed record CustomViewInfo(string Code, string Name, string? Folder, bool IsPublished, DateTime ModifiedLocal);

/// <summary>Calls IntuiMetra Server's management API (/api/manage).</summary>
public sealed class CentralApi(Uri server)
{
    private readonly HttpClient _http = new() { BaseAddress = server };

    public Uri Server => server;
    public Uri DesignerUrl(string code) => new(server, $"design/{Uri.EscapeDataString(code)}");
    public Uri ViewerUrl(string code) => new(server, $"view/{Uri.EscapeDataString(code)}");

    public async Task<IReadOnlyList<CustomViewInfo>> ListAsync() =>
        await _http.GetFromJsonAsync<List<CustomViewInfo>>("api/manage/views") ?? [];

    public async Task<string> CreateAsync(string name, string? folder)
    {
        var r = await _http.PostAsJsonAsync("api/manage/views", new { name, folder });
        await EnsureOk(r);
        var body = await r.Content.ReadFromJsonAsync<CreateResult>();
        return body!.Code;
    }

    public async Task PublishAsync(string code) =>
        await EnsureOk(await _http.PostAsync($"api/manage/views/{Uri.EscapeDataString(code)}/publish", null));

    private static async Task EnsureOk(HttpResponseMessage r)
    {
        if (r.IsSuccessStatusCode) return;
        var text = await r.Content.ReadAsStringAsync();
        throw new InvalidOperationException(string.IsNullOrWhiteSpace(text) ? r.ReasonPhrase : text.Trim('"'));
    }

    private sealed record CreateResult(string Code);
}
