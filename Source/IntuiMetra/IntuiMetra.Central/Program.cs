using System.Diagnostics;

namespace IntuiMetra.Central;

// IntuiMetra Central — spike (design note M2–M4).
// A client of IntuiMetra Server, like IFMonitor with HermesServer. It opens on the web viewer
// (M39), with Design, Manage views and Options added to the status bar; it manages Custom Views
// through the server's management API and designs them in the server's web designer, both in
// WebView2. It holds no database credentials.
//   IntuiMetra.Central.exe [serverUrl] [--view CODE | --design CODE | --manage | --options | --automation]
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Fail("Unexpected error", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"FATAL {e.ExceptionObject}");
        ApplicationConfiguration.Initialize();

        var server = new Uri(args.FirstOrDefault(a => a.StartsWith("http", StringComparison.OrdinalIgnoreCase)) ?? $"https://localhost:{IntuiMetra.Shared.AdminConnection.DefaultAdminPort}/");   // the admin port (M41)
        var design = args.SkipWhile(a => a != "--design").Skip(1).FirstOrDefault();
        var view = args.SkipWhile(a => a != "--view").Skip(1).FirstOrDefault();
        Log.Write($"Start: server {server}{(design is null ? "" : $", design {design}")}");

        var api = new CentralApi(server);
        if (api.Connection.Problem is { } problem)
        {
            Log.Write($"Start refused: {problem}");
            MessageBox.Show(problem, "IntuiMetra Central", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        Log.Write($"Client certificate {api.Connection.Certificate!.Subject} ({api.Connection.Certificate.Thumbprint})");
        Application.Run(args.Contains("--options") ? PageWindow.Options(api, view)
                      : args.Contains("--automation") ? PageWindow.Automation(api)
                      : args.Contains("--manage") ? new ManageViewsForm(api, async code => Process.Start(new ProcessStartInfo((await api.BrowserViewerUrlAsync(code)).ToString()) { UseShellExecute = true }))
                      : design is not null ? new DesignerForm(api, design, design)
                      : new CentralForm(api, view));
    }

    public static void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        MessageBox.Show(ex.Message, what, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}
