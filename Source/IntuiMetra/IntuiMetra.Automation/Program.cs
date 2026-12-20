namespace IntuiMetra.Automation;

// IntuiMetra automation runner — spike (design note M40).
// A tray app, part of the Central install, started at Windows sign-in (by the installer, not
// by itself). It runs this PC's automation jobs as the signed-in user, monitored by IntuiMetra
// Server through its polls. One per user session.
//   IntuiMetra.Automation.exe [serverUrl]
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var single = new Mutex(true, @"Local\IntuiMetra.Automation", out var first);
        if (!first) return;   // already running in this session
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Write($"ERROR {e.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"FATAL {e.ExceptionObject}");
        ApplicationConfiguration.Initialize();
        var server = new Uri(args.FirstOrDefault(a => a.StartsWith("http", StringComparison.OrdinalIgnoreCase)) ?? $"https://localhost:{IntuiMetra.Shared.AdminConnection.DefaultAdminPort}/");   // the admin port (M41)
        var api = new RunnerApi(server);
        Log.Write(api.Connection.Problem is { } problem ? $"Cannot reach the admin port: {problem}"
            : $"Client certificate {api.Connection.Certificate!.Subject} ({api.Connection.Certificate.Thumbprint})");
        Application.Run(new RunnerContext(api));
    }
}
