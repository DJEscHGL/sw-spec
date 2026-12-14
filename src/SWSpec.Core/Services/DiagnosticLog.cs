using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace SWSpec.Core.Services;

/// <summary>
/// Потокобезопасный диагностический журнал приложения (<c>app.log</c>, <c>addin.log</c>, <c>updater.log</c>).
/// Записывает события и трассировки стека в <c>%LOCALAPPDATA%\SWSpec\logs</c> с ротацией свыше 5 МБ.
/// Никогда не выбрасывает исключений наружу, чтобы сбой логирования не нарушал работу UI/CAD.
/// </summary>
public static class DiagnosticLog
{
    public const string AppLogFileName = "app.log";
    public const string AddInLogFileName = "addin.log";
    public const string UpdaterLogFileName = "updater.log";

    private const long MaxLogBytes = 5L * 1024 * 1024;
    private static readonly object SyncRoot = new();

    /// <summary>Возвращает каталог журналов (<c>%LOCALAPPDATA%\SWSpec\logs</c>).</summary>
    public static string GetLogsDirectory()
    {
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(local))
            {
                return Path.Combine(local, "SWSpec", "logs");
            }
        }
        catch
        {
        }

        try
        {
            var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (!string.IsNullOrWhiteSpace(common))
            {
                return Path.Combine(common, "SWSpec", "logs");
            }
        }
        catch
        {
        }

        return Path.Combine(Path.GetTempPath(), "SWSpec", "logs");
    }

    public static void Info(string component, string message, string logFileName = AppLogFileName) =>
        WriteEntry(GetLogsDirectory(), logFileName, "INFO", component, message, null);

    public static void Warn(string component, string message, Exception? ex = null, string logFileName = AppLogFileName) =>
        WriteEntry(GetLogsDirectory(), logFileName, "WARN", component, message, ex);

    public static void Error(string component, string message, Exception? ex = null, string logFileName = AppLogFileName) =>
        WriteEntry(GetLogsDirectory(), logFileName, "ERROR", component, message, ex);

    /// <summary>Записывает диагностическую запись в указанный каталог и файл (используется также в модульных тестах).</summary>
    public static void WriteEntry(
        string logsDirectory,
        string logFileName,
        string level,
        string component,
        string message,
        Exception? exception = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(logsDirectory))
            {
                return;
            }

            Directory.CreateDirectory(logsDirectory);
            var safeFileName = string.IsNullOrWhiteSpace(logFileName) ? AppLogFileName : Path.GetFileName(logFileName);
            var targetPath = Path.Combine(logsDirectory, safeFileName);

            var sb = new StringBuilder(256);
            sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
              .Append(" [")
              .Append((level ?? "INFO").PadRight(5))
              .Append("] [")
              .Append(string.IsNullOrWhiteSpace(component) ? "Core" : component)
              .Append("] ")
              .Append(message);

            if (exception != null)
            {
                sb.AppendLine()
                  .Append(exception);
            }

            sb.AppendLine();
            var lineText = sb.ToString();

            lock (SyncRoot)
            {
                RotateIfNeeded(targetPath);
                File.AppendAllText(targetPath, lineText, new UTF8Encoding(false));
            }
        }
        catch
        {
            // Ошибка записи журнала не должна приводить к вторичному отказу приложения
        }
    }

    private static void RotateIfNeeded(string logPath)
    {
        var fi = new FileInfo(logPath);
        if (!fi.Exists || fi.Length < MaxLogBytes)
        {
            return;
        }

        var archivePath = logPath + ".1";
        if (File.Exists(archivePath))
        {
            File.Delete(archivePath);
        }
        File.Move(logPath, archivePath);
    }
}
