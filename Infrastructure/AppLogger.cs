using System.Text;

namespace BLVideoForge.Infrastructure;

internal static class AppLogger
{
    private static readonly object Sync = new();
    private static StreamWriter? _writer;
    private static string _currentPath = string.Empty;

    public static event EventHandler<LogEventArgs>? EntryWritten;

    public static string CurrentPath
    {
        get
        {
            lock (Sync)
            {
                return _currentPath;
            }
        }
    }

    public static void Initialize(string path)
    {
        lock (Sync)
        {
            _currentPath = Path.GetFullPath(path);
            try
            {
                _writer?.Dispose();
                _writer = new StreamWriter(_currentPath, append: true, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true))
                {
                    AutoFlush = true
                };
            }
            catch
            {
                _writer = null;
            }
        }
    }

    public static void Info(string message) => Write("INFO", message);
    public static void Warning(string message) => Write("WARN", message);
    public static void Error(string message) => Write("ERROR", message);

    public static void Warning(Exception exception, string message) =>
        Write("WARN", $"{message}: {exception.Message}");

    public static void Fatal(Exception exception, string message) =>
        Write("FATAL", $"{message}{Environment.NewLine}{exception}");

    public static void Write(string level, string message)
    {
        var entry = new LogEventArgs(DateTime.Now, level, message);
        var line = entry.ToString();

        lock (Sync)
        {
            try
            {
                _writer?.WriteLine(line);
            }
            catch
            {
                // The UI can still receive the log entry when the portable directory is read-only.
            }
        }

        EntryWritten?.Invoke(null, entry);
    }

    public static void Dispose()
    {
        lock (Sync)
        {
            _writer?.Dispose();
            _writer = null;
            _currentPath = string.Empty;
        }
    }
}

internal sealed class LogEventArgs : EventArgs
{
    public LogEventArgs(DateTime timestamp, string level, string message)
    {
        Timestamp = timestamp;
        Level = level;
        Message = message;
    }

    public DateTime Timestamp { get; }
    public string Level { get; }
    public string Message { get; }

    public override string ToString() => $"{Timestamp:yyyy-MM-dd HH:mm:ss} [{Level}] {Message}";
}
