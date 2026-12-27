namespace IntuiMetra.Automation;

/// <summary>The tray app's log: %LOCALAPPDATA%\IntuiForge\IntuiMetra Automation\automation.log (per user).</summary>
internal static class Log
{
    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntuiForge", "IntuiMetra Automation");
    public static readonly string File_ = Path.Combine(Folder, "automation.log");
    private static readonly object Gate = new();

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(File_, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {message}{Environment.NewLine}");
            }
        }
        catch { /* logging must never stop the app */ }
    }
}
