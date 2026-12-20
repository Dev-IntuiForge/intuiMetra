using IntuiMetra.Shared;
using Microsoft.Web.WebView2.Core;

namespace IntuiMetra.Central;

/// <summary>
/// What every Central window's WebView2 needs for the admin port (M41): the client certificate
/// when the server asks for one (picked without asking the user), and the admin key on every
/// request to the server, frames and page requests included.
/// </summary>
internal static class WebViewSetup
{
    public static async Task ApplyAsync(CoreWebView2 web, CentralApi api)
    {
        var conn = api.Connection;
        if (conn.Problem is { } problem) throw new InvalidOperationException(problem);
        var key = await conn.GetKeyAsync();
        var server = conn.Server;
        var thumbprint = conn.Certificate!.Thumbprint;

        // Central's mark, kept for the page scripts' sake; the port is what the server trusts now.
        web.Settings.UserAgent += " IntuiMetraCentral/1";

        web.ClientCertificateRequested += (_, e) =>
        {
            if (string.Equals(e.Host, server.Host, StringComparison.OrdinalIgnoreCase) && e.Port == server.Port)
            {
                var mine = e.MutuallyTrustedCertificates.FirstOrDefault(c => string.Equals(c.ToX509Certificate2().Thumbprint, thumbprint, StringComparison.OrdinalIgnoreCase));
                if (mine is not null) e.SelectedCertificate = mine;
                else Log.Write($"Client certificate {thumbprint} was not offered by WebView2 ({e.MutuallyTrustedCertificates.Count} offered)");
            }
            e.Handled = true;   // never the certificate picker
        };

        var origin = server.GetLeftPart(UriPartial.Authority);
        web.AddWebResourceRequestedFilter(origin + "/*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        web.WebResourceRequested += (_, e) =>
        {
            if (e.Request.Uri.StartsWith(origin + "/", StringComparison.OrdinalIgnoreCase))
                e.Request.Headers.SetHeader(AdminConnection.KeyHeader, key);
        };
    }
}
