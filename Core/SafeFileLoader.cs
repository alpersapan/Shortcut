using System.IO;
using System.Text;

namespace Shortcut.Core;

public static class SafeFileLoader
{
    public const long MaxTextFileBytes = 10 * 1024 * 1024; // 10 MB

    public static string ReadTextSafe(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Geçersiz dosya yolu.", nameof(filePath));
        }

        var fi = new FileInfo(filePath);
        if (!fi.Exists)
        {
            throw new FileNotFoundException("Dosya bulunamadı.", filePath);
        }

        if (fi.Length > MaxTextFileBytes)
        {
            double sizeMb = fi.Length / (1024.0 * 1024.0);
            throw new InvalidOperationException(
                $"Dosya boyutu ({sizeMb:F1} MB) maksimum 10 MB sınırını aşıyor.");
        }

        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}

