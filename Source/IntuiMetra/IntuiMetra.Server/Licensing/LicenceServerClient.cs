using System.Net.Http.Json;
using System.Text.Json;

namespace IntuiMetra.Server.Licensing;

// The few Licence Server shapes IntuiMetra reads (RIQ.LicenceServer, the IFLicenceServer service).
// Own copies rather than a reference to RIQ.Shared.Conferment: that client keeps one seat per
// instance, trusts any certificate and lives in another repository.
public sealed record LsPp5(int QuantityOrdered, string ProductName, string OptionName, Dictionary<string, string>? CustomParameters);
public sealed record LsDocument(bool IsLicensed, string ResponseMessage, bool ExpiryWarning, string? ExpiryMessage, string ExpiryState,
    string LicenceId, string ProductName, string ProductOptionName, DateTimeOffset LicenseExpiryLocal, int HeartbeatIntervalSeconds, LsPp5? PP5Json);
internal sealed record LsResult(bool Success, string ResponseMessage, LsDocument? Document);
internal sealed record LsAllocation(bool Success, bool HasAllocation, string? LicenceId);

/// <summary>What a Licence Server call came to. Unreachable is not a refusal: the caller may
/// keep its last good answer for a while (§8, M44).</summary>
public sealed record LsReply(bool Reachable, bool Success, string Message, LsDocument? Document)
{
    public static LsReply Unreachable(string why) => new(false, false, why, null);
}

/// <summary>
/// Calls the Licence Server: the app port (58001) for validate, acquire, heartbeat, release,
/// status and allocation; the admin port (58002) for activate and allocation, with the admin
/// credential from /admin/localkey, which the Licence Server gives only to its own PC.
/// The certificate is checked normally (the IntuiForge root is trusted on the PC).
/// </summary>
public sealed class LicenceServerClient
{
    public const string ProviderId = "INTUIMETRA";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly ILogger<LicenceServerClient> _log;
    private string? _adminKey;

    public LicenceServerClient(IConfiguration config, ILogger<LicenceServerClient> log)
    {
        _log = log;
        App = new Uri((config["IntuiMetra:LicenceServer"] ?? "https://localhost:58001").TrimEnd('/') + "/");
        var admin = config["IntuiMetra:LicenceServerAdmin"];
        Admin = admin is { Length: > 0 } ? new Uri(admin.TrimEnd('/') + "/")
              : new UriBuilder(App) { Port = App.Port == 58001 ? 58002 : App.Port + 1 }.Uri;
    }

    public Uri App { get; }
    public Uri Admin { get; }

    public Task<LsReply> ValidateAsync(string licenceId, CancellationToken ct = default) =>
        PostAsync(App, "licence/validate", new { licenceId, appId = "IntuiMetra", installationId = Environment.MachineName, version = Version, localTime = DateTimeOffset.Now }, ct);

    public Task<LsReply> AcquireAsync(string licenceId, string clientId, CancellationToken ct = default) =>
        PostAsync(App, "licence/acquire", new { licenceId, clientId, appId = "IntuiMetra", installationId = Environment.MachineName, version = Version, localTime = DateTimeOffset.Now }, ct);

    public Task<LsReply> HeartbeatAsync(string licenceId, string clientId, CancellationToken ct = default) =>
        PostAsync(App, "licence/heartbeat", new { licenceId, clientId, localTime = DateTimeOffset.Now }, ct);

    public Task<LsReply> ReleaseAsync(string licenceId, string clientId, CancellationToken ct = default) =>
        PostAsync(App, "licence/release", new { licenceId, clientId }, ct);

    /// <summary>Seats in use: the status message is "qty=5 alloc=0 float=2 expiry=None".</summary>
    public async Task<(int Quantity, int InUse)?> SeatsInUseAsync(string licenceId, CancellationToken ct = default)
    {
        var r = await GetAsync(App, $"licence/status?licenceId={Uri.EscapeDataString(licenceId)}", ct);
        if (!r.Success) return null;
        var parts = r.Message.Split(' ').Select(p => p.Split('=')).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);
        int N(string k) => parts.TryGetValue(k, out var v) && int.TryParse(v, out var n) ? n : 0;
        return (N("qty"), N("alloc") + N("float"));
    }

    /// <summary>The licence applied for a product (viewer or central), kept in the Licence
    /// Server's allocation table as ProviderId INTUIMETRA, ProviderType Viewer or Central.</summary>
    public async Task<(bool Reachable, string? LicenceId)> AllocatedAsync(string providerType, CancellationToken ct = default)
    {
        try
        {
            var a = await _http.GetFromJsonAsync<LsAllocation>(new Uri(App, $"licence/allocation/{ProviderId}/{providerType}"), Json, ct);
            return (true, a is { Success: true, HasAllocation: true } ? a.LicenceId : null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return (false, null);
        }
    }

    // ---- admin (same PC only) ----

    public async Task<LsReply> ActivateAsync(string licenceId, string activationPassword, CancellationToken ct = default) =>
        await AdminPostAsync("admin/activate", new { licenceId, activationPassword, soloServerUrl = "" }, ct);

    public async Task<LsReply> AllocateAsync(string providerType, string licenceId, CancellationToken ct = default) =>
        await AdminPostAsync("admin/allocation", new { providerId = ProviderId, providerType, licenceId }, ct);

    public async Task<LsReply> RefreshAsync(string licenceId, CancellationToken ct = default) =>
        await AdminPostAsync("admin/refresh", new { licenceId }, ct);

    private async Task<LsReply> AdminPostAsync(string path, object body, CancellationToken ct)
    {
        if (_adminKey is null)
        {
            try
            {
                using var doc = JsonDocument.Parse(await _http.GetStringAsync(new Uri(Admin, "admin/localkey"), ct));
                _adminKey = doc.RootElement.TryGetProperty("adminCredential", out var k) ? k.GetString() : null;
            }
            catch (Exception ex)
            {
                return LsReply.Unreachable($"Couldn't get the Licence Server's admin key ({ex.Message}). Apply licence works only on the Licence Server's own PC.");
            }
            if (string.IsNullOrEmpty(_adminKey)) return LsReply.Unreachable("The Licence Server gave no admin key.");
        }
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(Admin, path)) { Content = JsonContent.Create(body, options: Json) };
        req.Headers.Add("X-Admin-Credential", _adminKey);
        var reply = await SendAsync(req, ct);
        if (reply is { Reachable: true, Success: false } && reply.Message.Contains("403")) _adminKey = null;
        return reply;
    }

    private Task<LsReply> PostAsync(Uri root, string path, object body, CancellationToken ct) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, new Uri(root, path)) { Content = JsonContent.Create(body, options: Json) }, ct);

    private Task<LsReply> GetAsync(Uri root, string path, CancellationToken ct) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, new Uri(root, path)), ct);

    private async Task<LsReply> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        using (req)
        {
            HttpResponseMessage response;
            try { response = await _http.SendAsync(req, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var why = ex.InnerException?.Message ?? ex.Message;
                _log.LogDebug("Licence Server {Path} unreachable: {Why}", req.RequestUri?.AbsolutePath, why);
                return LsReply.Unreachable($"The Licence Server at {req.RequestUri?.GetLeftPart(UriPartial.Authority)} can't be reached ({why})");
            }
            using (response)
            {
                // 400 and 403 are answers (a refusal), not an outage; anything else 4xx/5xx is treated as an outage.
                if (!response.IsSuccessStatusCode && (int)response.StatusCode is not (400 or 403))
                    return LsReply.Unreachable($"The Licence Server answered {(int)response.StatusCode} {response.ReasonPhrase}");
                try
                {
                    var r = await response.Content.ReadFromJsonAsync<LsResult>(Json, ct);
                    return new LsReply(true, r?.Success == true, r?.ResponseMessage ?? $"{(int)response.StatusCode}", r?.Document);
                }
                catch
                {
                    return new LsReply(true, false, $"{(int)response.StatusCode} {response.ReasonPhrase}", null);
                }
            }
        }
    }

    private static string Version => typeof(LicenceServerClient).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
}
