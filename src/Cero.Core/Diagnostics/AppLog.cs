using Cero.Core.Persistence;

namespace Cero.Core.Diagnostics;

public enum LogLevel
{
    Debug,
    Info,
    Warn,
    Error,
    Fatal
}

public enum LogLayer
{
    App,
    Core,
    Platform,
    Native,
    Mpv
}

/// <summary>Thread-safe layer-split rotating file logger that never throws to callers.</summary>
public static class AppLog
{
    public const long DefaultMaxLogBytes = 2 * 1024 * 1024; // 2 MB per layer

    private static readonly Lock Gate = new();
    private static readonly Dictionary<LogLayer, (string Current, string Previous)> CustomPaths = [];
    private static string? _customDirectory;
    private static long _maxLogBytes = DefaultMaxLogBytes;

    public static void EnsureLogsDirectory()
    {
        try
        {
            string dir;
            lock (Gate)
                dir = _customDirectory ?? AppPaths.LogsDirectory;

            Directory.CreateDirectory(dir);
        }
        catch
        {
            // Logging must never throw or crash the application.
        }
    }

    public static void Configure(string logFilePath, string previousLogFilePath, long maxLogBytes = DefaultMaxLogBytes)
    {
        lock (Gate)
        {
            string current = string.IsNullOrWhiteSpace(logFilePath) ? AppPaths.LogFile : logFilePath;
            string previous = string.IsNullOrWhiteSpace(previousLogFilePath) ? AppPaths.PreviousLogFile : previousLogFilePath;
            CustomPaths[LogLayer.App] = (current, previous);
            _maxLogBytes = maxLogBytes > 0 ? maxLogBytes : DefaultMaxLogBytes;
        }
    }

    public static void ConfigureDirectory(string logsDirectory, long maxLogBytes = DefaultMaxLogBytes)
    {
        lock (Gate)
        {
            _customDirectory = string.IsNullOrWhiteSpace(logsDirectory) ? null : logsDirectory;
            CustomPaths.Clear();
            _maxLogBytes = maxLogBytes > 0 ? maxLogBytes : DefaultMaxLogBytes;
        }
    }

    public static void ResetDefaults()
    {
        lock (Gate)
        {
            _customDirectory = null;
            CustomPaths.Clear();
            _maxLogBytes = DefaultMaxLogBytes;
        }
    }

    public static void Debug(string source, string message, Exception? ex = null) =>
        Debug(LogLayer.App, source, message, ex);

    public static void Debug(LogLayer layer, string source, string message, Exception? ex = null)
    {
#if DEBUG
        Write(layer, LogLevel.Debug, source, message, ex);
#endif
    }

    public static void Info(string source, string message, Exception? ex = null) =>
        Write(LogLayer.App, LogLevel.Info, source, message, ex);

    public static void Info(LogLayer layer, string source, string message, Exception? ex = null) =>
        Write(layer, LogLevel.Info, source, message, ex);

    public static void Warn(string source, string message, Exception? ex = null) =>
        Write(LogLayer.App, LogLevel.Warn, source, message, ex);

    public static void Warn(LogLayer layer, string source, string message, Exception? ex = null) =>
        Write(layer, LogLevel.Warn, source, message, ex);

    public static void Error(string source, string message, Exception? ex = null) =>
        Write(LogLayer.App, LogLevel.Error, source, message, ex);

    public static void Error(LogLayer layer, string source, string message, Exception? ex = null) =>
        Write(layer, LogLevel.Error, source, message, ex);

    public static void Error(string source, Exception ex) =>
        Write(LogLayer.App, LogLevel.Error, source, ex.Message, ex);

    public static void Error(LogLayer layer, string source, Exception ex) =>
        Write(layer, LogLevel.Error, source, ex.Message, ex);

    public static void Fatal(string source, string message, Exception? ex = null) =>
        Write(LogLayer.App, LogLevel.Fatal, source, message, ex);

    public static void Fatal(LogLayer layer, string source, string message, Exception? ex = null) =>
        Write(layer, LogLevel.Fatal, source, message, ex);

    public static void Fatal(string source, Exception? ex) =>
        Write(LogLayer.App, LogLevel.Fatal, source, ex?.Message ?? "Unhandled fatal error", ex);

    public static void Fatal(LogLayer layer, string source, Exception? ex) =>
        Write(layer, LogLevel.Fatal, source, ex?.Message ?? "Unhandled fatal error", ex);

    private static (string Current, string Previous) ResolvePathsLocked(LogLayer layer)
    {
        if (CustomPaths.TryGetValue(layer, out var overridden))
            return overridden;

        string dir = _customDirectory ?? AppPaths.LogsDirectory;
        string stem = layer switch
        {
            LogLayer.Core => "core",
            LogLayer.Platform => "platform",
            LogLayer.Native => "native",
            LogLayer.Mpv => "mpv",
            _ => "app"
        };

        return (Path.Combine(dir, $"{stem}.log"), Path.Combine(dir, $"{stem}.prev.log"));
    }

    private static void Write(LogLayer layer, LogLevel level, string source, string message, Exception? ex)
    {
        try
        {
            string safeSource = string.IsNullOrWhiteSpace(source) ? layer.ToString() : source;
            string line = ex is null
                ? $"{DateTimeOffset.Now:O} [{level}] [{safeSource}] {message}{Environment.NewLine}"
                : $"{DateTimeOffset.Now:O} [{level}] [{safeSource}] {message} {ex}{Environment.NewLine}";

            lock (Gate)
            {
                var (logPath, prevPath) = ResolvePathsLocked(layer);
                string? dir = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                var info = new FileInfo(logPath);
                if (info.Exists && info.Length >= _maxLogBytes)
                    File.Move(logPath, prevPath, overwrite: true);

                AppendLineWithRetry(logPath, line);
            }
        }
        catch
        {
            // Logging must never throw or crash the application.
        }
    }

    private static void AppendLineWithRetry(string path, string line)
    {
        byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(line);
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                stream.Write(utf8);
                return;
            }
            catch (IOException) when (attempt < 3)
            {
                Thread.Sleep(15);
            }
        }
    }
}
