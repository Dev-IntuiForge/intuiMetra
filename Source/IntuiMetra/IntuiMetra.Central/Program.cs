namespace IntuiMetra.Central;

// IntuiMetra Central — spike (design note M2–M4).
// A client of IntuiMetra Server, like IFMonitor with HermesServer: it lists and manages
// Custom Views through the server's management API and designs them by opening the
// server's web designer in WebView2. It holds no database credentials.
//   IntuiMetra.Central.exe [serverUrl] [--design CODE | --view CODE | --options]
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Fail("Unexpected error", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"FATAL {e.ExceptionObject}");
        ApplicationConfiguration.Initialize();

        var server = new Uri(args.FirstOrDefault(a => a.StartsWith("http", StringComparison.OrdinalIgnoreCase)) ?? "https://localhost:7055/");
        var design = args.SkipWhile(a => a != "--design").Skip(1).FirstOrDefault();
        var view = args.SkipWhile(a => a != "--view").Skip(1).FirstOrDefault();
        Log.Write($"Start: server {server}{(design is null ? "" : $", design {design}")}");

        var api = new CentralApi(server);
        Application.Run(args.Contains("--options") ? new OptionsForm(api, null)
                      : design is not null ? new DesignerForm(api, design, design)
                      : view is not null ? new ViewerForm(api, view, view)
                      : new MainForm(api));
    }

    public static void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        MessageBox.Show(ex.Message, what, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}
