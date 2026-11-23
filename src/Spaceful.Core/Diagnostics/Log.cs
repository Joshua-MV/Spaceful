using System.Globalization;
using Spaceful.Core.FileSystem;

namespace Spaceful.Core.Diagnostics;

/// <summary>
/// Local, privacy-preserving error log. Records only an area name, the exception type and its
/// HRESULT — never messages, paths, file names or stack traces, which can contain personal data.
/// The log stays on this PC and is capped at 256 KB.
/// </summary>
public static class Log
{
    private const long MaxBytes = 256 * 1024;
    private static readonly Lock Gate = new();

    public static void Error(string area, Exception exception)
    {
        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"{DateTime.UtcNow:O}\t{area}\t{exception.GetType().FullName}\t0x{exception.HResult:X8}{Environment.NewLine}");
        Write(line);
    }

    public static void Info(string area, string message)
    {
        string line = string.Create(CultureInfo.InvariantCulture, $"{DateTime.UtcNow:O}\t{area}\t{message}{Environment.NewLine}");
        Write(line);
    }

    private static void Write(string line)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.LogDirectory);
                string path = Path.Combine(AppPaths.LogDirectory, "spaceful.log");
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes)
                {
                    File.Move(path, path + ".1", overwrite: true);
                }

                File.AppendAllText(path, line);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never take the app down.
        }
    }
}
