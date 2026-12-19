namespace IntuiMetra.Central;

// IntuiMetra Central — spike (design note M2–M4).
// A client of IntuiMetra Server, like IFMonitor with HermesServer: it lists and manages
// Custom Views through the server's management API and designs them by opening the
// server's web designer in WebView2. It holds no database credentials.
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        // Spike: server address from the first argument, else the local dev server.
        var server = new Uri(args.Length > 0 ? args[0] : "https://localhost:7055/");
        Application.Run(new MainForm(new CentralApi(server)));
    }
}
