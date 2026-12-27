using IntuiMetra.Shared;

namespace IntuiMetra.Automation;

// IntuiMetra automation: a tray app on the server's PC (M61, M65). It shows the automation schedule, what is next
// and what went wrong. The server keeps the schedule and runs it, whether or not this is open.
// Windows starts it at sign-in (the installer sees to that). One per user session: starting it again opens the schedule.
//   IntuiMetra.Automation.exe [serverUrl] [--schedule]
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var again = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\IntuiMetra.Automation.Open");
        using var single = new Mutex(true, @"Local\IntuiMetra.Automation", out var first);
        if (!first) { again.Set(); return; }
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Write($"ERROR {e.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"FATAL {e.ExceptionObject}");
        ApplicationConfiguration.Initialize();
        var server = new Uri(args.FirstOrDefault(a => a.StartsWith("http", StringComparison.OrdinalIgnoreCase)) ?? $"https://localhost:{AdminConnection.DefaultAdminPort}/");   // the admin port (M41)
        var connection = new AdminConnection(server);
        Log.Write($"Start: server {server}. " + (connection.Problem ?? $"Client certificate {connection.Certificate!.Subject} ({connection.Certificate.Thumbprint})"));
        Application.Run(new TrayContext(connection, again, args.Contains("--schedule")));
    }
}
