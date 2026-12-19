namespace IntuiMetra.Central;

/// <summary>Simple file log: %LOCALAPPDATA%\IntuiForge\IntuiMetra Central\central.log (per user, Citrix-safe).</summary>
internal static class Log
{
    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntuiForge", "IntuiMetra Central");
    private static readonly string File_ = Path.Combine(Folder, "central.log");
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
        catch { /* logging must never break the app */ }
    }

    public static void Error(string what, Exception ex) => Write($"ERROR {what}: {ex}");
}
