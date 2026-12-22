using System.Net.Http.Json;
using IntuiMetra.Shared;

namespace IntuiMetra.Central;

/// <summary>Owners: unique owner names of users, groups and locations. None = published to everyone (M11).</summary>
public sealed record CustomViewInfo(string Code, string Name, string? Folder, string[] Owners, bool IsPublished, DateTime ModifiedLocal, bool IsUserDefined = true, bool IsEditable = true);

public sealed record ThemeInfo(string Id, string Label, bool Dark)
{
    public override string ToString() => Label;
}
public sealed record AppearanceInfo(string ViewerTheme, string DesignerTheme, string ViewerCss, string DesignerCss, string StandardTheme, ThemeInfo[] Themes);
/// <summary>Custom: the site has its own loading image; otherwise the IntuiMetra spinner.</summary>
public sealed record SpinnerInfo(bool Custom, string Url);

/// <summary>Calls IntuiMetra Server's management API (/api/manage) on the admin port (M41).</summary>
public sealed class CentralApi(Uri server)
{
    public AdminConnection Connection { get; } = new(server);
    private HttpClient? _client;
    private HttpClient _http => _client ??= Connection.CreateClient();

    public Uri Server => server;

    /// <summary>A Custom View for a browser: on the server's main port, since browsers can't use the admin port.</summary>
    public async Task<Uri> BrowserViewerUrlAsync(string code)
    {
        var about = await _http.GetFromJsonAsync<AboutPorts>("api/about");
        var b = new UriBuilder(server) { Port = about?.Ports?.Main ?? 7055 };
        return new(b.Uri, $"view/{Uri.EscapeDataString(code)}");
    }
    private sealed record Ports(int Main, int Admin);
    private sealed record AboutPorts(Ports? Ports);
    /// <summary>No code: a new Custom View.</summary>
    public Uri DesignerUrl(string? code) => new(server, code is null ? "design" : $"design/{Uri.EscapeDataString(code)}");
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

    public async Task DeleteAsync(string code) =>
        await EnsureOk(await _http.DeleteAsync($"api/manage/views/{Uri.EscapeDataString(code)}"));

    // Appearance (M38): themes, custom CSS and the loading image.
    public async Task<AppearanceInfo> GetAppearanceAsync() =>
        (await _http.GetFromJsonAsync<AppearanceInfo>("api/manage/appearance"))!;

    public async Task SaveAppearanceAsync(string viewerTheme, string designerTheme, string viewerCss, string designerCss) =>
        await EnsureOk(await _http.PutAsJsonAsync("api/manage/appearance", new { viewerTheme, designerTheme, viewerCss, designerCss }));

    public async Task<SpinnerInfo> GetSpinnerAsync() =>
        (await _http.GetFromJsonAsync<SpinnerInfo>("api/manage/appearance/spinner"))!;

    public async Task<byte[]> GetBytesAsync(string url) => await _http.GetByteArrayAsync(url.TrimStart('/'));

    public async Task UploadSpinnerAsync(byte[] image) =>
        await EnsureOk(await _http.PutAsync("api/manage/appearance/spinner", new ByteArrayContent(image)));

    public async Task ResetSpinnerAsync() =>
        await EnsureOk(await _http.DeleteAsync("api/manage/appearance/spinner"));

    private static async Task EnsureOk(HttpResponseMessage r)
    {
        if (r.IsSuccessStatusCode) return;
        var text = await r.Content.ReadAsStringAsync();
        throw new InvalidOperationException(string.IsNullOrWhiteSpace(text) ? r.ReasonPhrase : text.Trim('"'));
    }

    private sealed record CreateResult(string Code);
}
