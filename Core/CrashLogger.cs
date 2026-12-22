using System.IO;
using System.Text;

namespace Shortcut.Core;

public static class CrashLogger
{
    private const long MaxLogBytes = 512 * 1024;
    private static readonly object SyncRoot = new();

    public static string LogFilePath
    {
        get
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Shortcut",
                "logs");
            return Path.Combine(dir, "crash.log");
        }
    }

    public static void Log(string source, Exception? ex)
    {
        if (ex is null)
        {
            return;
        }

        try
        {
            string path = LogFilePath;
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string version = UpdateService.FormatVersion(UpdateService.GetCurrentVersion());
            var sb = new StringBuilder();
            sb.AppendLine($"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] [{source}] [{version}]");
            sb.AppendLine($"{ex.GetType().FullName}: {ex.Message}");
            if (!string.IsNullOrWhiteSpace(ex.StackTrace))
            {
                sb.AppendLine(ex.StackTrace);
            }

            if (ex.InnerException is not null)
            {
                sb.AppendLine($"--- Inner: {ex.InnerException.GetType().FullName}: {ex.InnerException.Message} ---");
                if (!string.IsNullOrWhiteSpace(ex.InnerException.StackTrace))
                {
                    sb.AppendLine(ex.InnerException.StackTrace);
                }
            }

            sb.AppendLine(new string('-', 60));

            lock (SyncRoot)
            {
                RotateIfOversized(path);
                File.AppendAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }
        catch
        {
            // Never throw from a crash logger.
        }
    }

    private static void RotateIfOversized(string path)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists || fi.Length < MaxLogBytes)
        {
            return;
        }

        string archivePath = path + ".old";
        if (File.Exists(archivePath))
        {
            File.Delete(archivePath);
        }

        File.Move(path, archivePath);
    }
}

