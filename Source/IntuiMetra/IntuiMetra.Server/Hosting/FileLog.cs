namespace IntuiMetra.Server.Hosting;

/// <summary>
/// The server's log as a service, which has no console: a text file a day, kept for 30 days. Only the
/// levels appsettings.json lets through reach it.
/// </summary>
[ProviderAlias("File")]
public sealed class FileLog(string folder) : ILoggerProvider
{
    private const int KeepDays = 30;
    private readonly object _lock = new();
    private string? _current;

    public ILogger CreateLogger(string category) => new Logger(this, category);
    public void Dispose() { }

    public void Write(LogLevel level, string category, string message, Exception? ex)
    {
        var now = DateTime.Now;
        var text = $"{now:yyyy-MM-dd HH:mm:ss.fff} {level.ToString()[..4].ToUpperInvariant()} {category[(category.LastIndexOf('.') + 1)..]}: {message}{(ex is null ? "" : Environment.NewLine + ex)}{Environment.NewLine}";
        lock (_lock)
        {
            try
            {
                var path = Path.Combine(folder, $"IntuiMetra-{now:yyyy-MM-dd}.log");
                if (path != _current)
                {
                    Directory.CreateDirectory(folder);
                    foreach (var old in new DirectoryInfo(folder).EnumerateFiles("IntuiMetra-*.log").Where(f => f.LastWriteTime < now.AddDays(-KeepDays)).ToList()) old.Delete();
                    _current = path;
                }
                File.AppendAllText(path, text);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // a full disk mustn't stop the server
        }
    }

    private sealed class Logger(FileLog file, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level != LogLevel.None;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
        {
            if (IsEnabled(level)) file.Write(level, category, format(state, ex), ex);
        }
    }
}
