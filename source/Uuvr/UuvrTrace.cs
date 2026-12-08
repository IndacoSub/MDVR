using System;
using System.IO;
using BepInEx.Logging;

namespace Uuvr;

// Close the trace file after each write so the last managed step is readable
// after a native crash. Keep errors visible in the BepInEx log as well.
public static class UuvrTrace
{
    private static readonly object FileLock = new();
    private static string? _traceFile;
    internal static ManualLogSource? Source { get; set; }

    internal static void Open(string directory, string version)
    {
        if (string.IsNullOrEmpty(directory)) return;
        Exception? fileError = null;
        lock (FileLock)
        {
            try
            {
                var path = Path.Combine(directory, "uuvr-trace.log");
                File.WriteAllText(path, $"UUVR {version} trace, UTC start {DateTime.UtcNow:O}{Environment.NewLine}");
                _traceFile = path;
            }
            catch (Exception exception)
            {
                _traceFile = null;
                fileError = exception;
            }
        }
        if (fileError != null) ReportFileFailure(fileError);
    }

    public static void Log(string message) => Write(LogLevel.Info, message);
    public static void LogWarning(string message) => Write(LogLevel.Warning, message);
    public static void LogError(string message) => Write(LogLevel.Error, message);

    internal static void LogError(string stage, Exception exception) =>
        Write(LogLevel.Error, $"{stage}: {UuvrReflection.Describe(exception)}", exception);

    private static void Write(LogLevel level, string message, Exception? detail = null)
    {
        bool fileWritten = false;
        Exception? fileError = null;
        lock (FileLock)
        {
            if (_traceFile != null)
            {
                try
                {
                    var prefix = level == LogLevel.Info ? "" : level.ToString().ToUpperInvariant() + " ";
                    var entry = $"{DateTime.Now:HH:mm:ss.fff}  {prefix}{message}{Environment.NewLine}";
                    if (detail != null) entry += detail + Environment.NewLine;
                    File.AppendAllText(_traceFile, entry);
                    fileWritten = true;
                }
                catch (Exception exception)
                {
                    _traceFile = null;
                    fileError = exception;
                }
            }
        }

        if (fileError != null) ReportFileFailure(fileError);
        if (!fileWritten || level != LogLevel.Info)
            WriteToBepInEx(level, !fileWritten && detail != null ? $"{message}{Environment.NewLine}{detail}" : message);
    }

    private static void ReportFileFailure(Exception exception) =>
        WriteToBepInEx(LogLevel.Warning, $"UUVR trace file unavailable. Continuing in the BepInEx log ({exception.GetType().Name}: {exception.Message}).");

    private static void WriteToBepInEx(LogLevel level, string message)
    {
        try { Source?.Log(level, message); }
        catch (Exception)
        {
            // A failing listener must not interrupt game-state restoration.
        }
    }
}
