using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace Shortcut.Core;

public sealed record ReleaseUpdateInfo(
    Version LatestVersion,
    string TagName,
    string DownloadUrl,
    long AssetSizeBytes,
    string ReleasePageUrl,
    string ReleaseNotes);

public sealed record UpdateCheckResult(
    bool Succeeded,
    bool HasUpdate,
    Version CurrentVersion,
    ReleaseUpdateInfo? Update = null,
    string? ErrorMessage = null);

public static class UpdateService
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/alpersapan/Shortcut/releases/latest";
    private const string ReleasesPageFallbackUrl = "https://github.com/alpersapan/Shortcut/releases/latest";
    private const long MinValidExeBytes = 1_000_000;

    private static readonly HttpClient SharedHttpClient = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(5)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"Shortcut-Updater/{FormatVersion(GetCurrentVersion())}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static Version GetCurrentVersion()
    {
        Version? raw = Assembly.GetExecutingAssembly().GetName().Version;
        if (raw is null)
        {
            return new Version(0, 2, 0);
        }

        return NormalizeVersion(raw);
    }

    public static string FormatVersion(Version version)
    {
        Version v = NormalizeVersion(version);
        return v.Revision > 0
            ? $"v{v.Major}.{v.Minor}.{v.Build}.{v.Revision}"
            : $"v{v.Major}.{v.Minor}.{v.Build}";
    }

    public static bool TryParseTagVersion(string? tagName, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tagName))
        {
            return false;
        }

        string cleaned = tagName.Trim();
        if (cleaned.StartsWith('v') || cleaned.StartsWith('V'))
        {
            cleaned = cleaned[1..];
        }

        int suffixIdx = cleaned.IndexOfAny(['-', '+']);
        if (suffixIdx >= 0)
        {
            cleaned = cleaned[..suffixIdx];
        }

        if (!Version.TryParse(cleaned, out Version? parsed) || parsed is null)
        {
            return false;
        }

        version = NormalizeVersion(parsed);
        return true;
    }

    public static bool IsNewerVersion(Version latest, Version current) =>
        NormalizeVersion(latest) > NormalizeVersion(current);

    public static bool TryParseGitHubReleaseJson(string json, out ReleaseUpdateInfo? info, out string? error)
    {
        info = null;
        error = null;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            string tagName = root.TryGetProperty("tag_name", out JsonElement tagEl)
                ? (tagEl.GetString() ?? string.Empty).Trim()
                : string.Empty;

            if (!TryParseTagVersion(tagName, out Version latestVer))
            {
                error = "GitHub sürüm etiketi okunamadı.";
                return false;
            }

            string htmlUrl = root.TryGetProperty("html_url", out JsonElement urlEl)
                ? (urlEl.GetString() ?? ReleasesPageFallbackUrl)
                : ReleasesPageFallbackUrl;

            string body = root.TryGetProperty("body", out JsonElement bodyEl)
                ? (bodyEl.GetString() ?? string.Empty).Trim()
                : string.Empty;

            string downloadUrl = string.Empty;
            long assetSize = 0;

            if (root.TryGetProperty("assets", out JsonElement assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement asset in assetsEl.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out JsonElement nameEl)
                        ? (nameEl.GetString() ?? string.Empty)
                        : string.Empty;

                    if (string.Equals(name, "Shortcut.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        downloadUrl = asset.TryGetProperty("browser_download_url", out JsonElement dlEl)
                            ? (dlEl.GetString() ?? string.Empty)
                            : string.Empty;
                        assetSize = asset.TryGetProperty("size", out JsonElement sizeEl) && sizeEl.TryGetInt64(out long s)
                            ? s
                            : 0;
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(downloadUrl) || !IsTrustedDownloadUrl(downloadUrl))
            {
                error = "Sürümde geçerli Shortcut.exe dosyası bulunamadı.";
                return false;
            }

            info = new ReleaseUpdateInfo(
                LatestVersion: latestVer,
                TagName: tagName,
                DownloadUrl: downloadUrl,
                AssetSizeBytes: assetSize,
                ReleasePageUrl: htmlUrl,
                ReleaseNotes: body);
            return true;
        }
        catch (Exception ex)
        {
            error = $"Sürüm bilgisi ayrıştırılamadı: {ex.Message}";
            return false;
        }
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        Version current = GetCurrentVersion();

        try
        {
            using var checkCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            checkCts.CancelAfter(TimeSpan.FromSeconds(12));

            using HttpResponseMessage response = await SharedHttpClient.GetAsync(
                LatestReleaseApiUrl,
                HttpCompletionOption.ResponseHeadersRead,
                checkCts.Token);

            if (!response.IsSuccessStatusCode)
            {
                string msg = (int)response.StatusCode == 403
                    ? "GitHub API hız sınırına ulaşıldı, biraz sonra tekrar deneyin."
                    : $"GitHub bağlantı hatası (HTTP {(int)response.StatusCode}).";
                return new UpdateCheckResult(false, false, current, ErrorMessage: msg);
            }

            string json = await response.Content.ReadAsStringAsync(checkCts.Token);
            if (!TryParseGitHubReleaseJson(json, out ReleaseUpdateInfo? info, out string? parseError) || info is null)
            {
                return new UpdateCheckResult(false, false, current, ErrorMessage: parseError ?? "Sürüm bilgisi okunamadı.");
            }

            bool hasUpdate = IsNewerVersion(info.LatestVersion, current);
            return new UpdateCheckResult(true, hasUpdate, current, Update: info);
        }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult(false, false, current, ErrorMessage: "Güncelleme kontrolü zaman aşımına uğradı.");
        }
        catch (HttpRequestException)
        {
            return new UpdateCheckResult(false, false, current, ErrorMessage: "İnternet bağlantısı veya GitHub erişimi yok.");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, current, ErrorMessage: $"Kontrol hatası: {ex.Message}");
        }
    }

    public static async Task<string> DownloadUpdateAsync(
        ReleaseUpdateInfo update,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (!IsTrustedDownloadUrl(update.DownloadUrl))
        {
            throw new InvalidOperationException("Güvenilmeyen indirme adresi engellendi.");
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "Shortcut-Update");
        Directory.CreateDirectory(tempDir);

        string safeTag = SanitizeFileName(update.TagName);
        string tempExePath = Path.Combine(tempDir, $"Shortcut-{safeTag}-{Environment.ProcessId}.exe");

        using HttpResponseMessage response = await SharedHttpClient.GetAsync(
            update.DownloadUrl,
            HttpCompletionOption.ResponseHeadersRead,
            ct);
        response.EnsureSuccessStatusCode();

        long totalBytes = response.Content.Headers.ContentLength ?? update.AssetSizeBytes;

        try
        {
            await using (Stream remoteStream = await response.Content.ReadAsStreamAsync(ct))
            await using (var localStream = new FileStream(tempExePath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
            {
                byte[] buffer = new byte[65536];
                long received = 0;
                int bytesRead;

                while ((bytesRead = await remoteStream.ReadAsync(buffer, ct)) > 0)
                {
                    await localStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                    received += bytesRead;

                    if (totalBytes > 0)
                    {
                        progress?.Report(Math.Clamp((double)received / totalBytes, 0.0, 1.0));
                    }
                }
            }

            ValidateDownloadedExecutable(tempExePath, update.AssetSizeBytes);
            progress?.Report(1.0);
            return tempExePath;
        }
        catch
        {
            TryDeleteFile(tempExePath);
            throw;
        }
    }

    public static bool CanSelfReplaceCurrentExecutable(out string? reason)
    {
        string? processPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(processPath) || !File.Exists(processPath))
        {
            reason = "Çalışan uygulama yolu belirlenemedi.";
            return false;
        }

        string fileName = Path.GetFileName(processPath);
        if (!string.Equals(fileName, "Shortcut.exe", StringComparison.OrdinalIgnoreCase))
        {
            reason = "Geliştirme ortamında otomatik güncelleme devre dışı.";
            return false;
        }

        string fullUpper = Path.GetFullPath(processPath).ToUpperInvariant();
        if (fullUpper.Contains(@"\BIN\DEBUG\", StringComparison.Ordinal) ||
            fullUpper.Contains(@"\BIN\RELEASE\", StringComparison.Ordinal))
        {
            reason = "Geliştirme derlemesi algılandı; indirme sayfasını kullanın.";
            return false;
        }

        reason = null;
        return true;
    }

    /// <summary>
    /// Launches a detached helper PowerShell script that waits for this process to exit,
    /// atomically replaces Shortcut.exe (with UAC elevation if inside Program Files),
    /// and relaunches the updated Shortcut.exe.
    /// </summary>
    public static bool LaunchSelfReplaceHelper(string downloadedExePath, out string? errorMessage)
    {
        errorMessage = null;

        if (!CanSelfReplaceCurrentExecutable(out string? reason))
        {
            errorMessage = reason;
            return false;
        }

        string targetExe = Environment.ProcessPath!;
        string targetDir = Path.GetDirectoryName(targetExe)!;
        bool needsElevation = !IsDirectoryWritable(targetDir);

        string tempDir = Path.Combine(Path.GetTempPath(), "Shortcut-Update");
        Directory.CreateDirectory(tempDir);
        string scriptPath = Path.Combine(tempDir, $"apply-update-{Environment.ProcessId}.ps1");

        string escapedSource = downloadedExePath.Replace("'", "''", StringComparison.Ordinal);
        string escapedTarget = targetExe.Replace("'", "''", StringComparison.Ordinal);
        string escapedScript = scriptPath.Replace("'", "''", StringComparison.Ordinal);
        string launchLine = needsElevation
            ? "Start-Process -FilePath 'explorer.exe' -ArgumentList @($target)"
            : "Start-Process -FilePath $target";

        string script = $$"""
            $ErrorActionPreference = 'Stop'
            $parentPid = {{Environment.ProcessId}}
            $source = '{{escapedSource}}'
            $target = '{{escapedTarget}}'
            $backup = "$target.bak"
            $selfScript = '{{escapedScript}}'

            # Wait up to 20 seconds for Shortcut.exe to exit cleanly
            for ($i = 0; $i -lt 80; $i++) {
                if (-not (Get-Process -Id $parentPid -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Milliseconds 250
            }

            Start-Sleep -Milliseconds 300

            $replaced = $false
            for ($attempt = 0; $attempt -lt 12; $attempt++) {
                try {
                    if (Test-Path $backup) { Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue }
                    if (Test-Path $target) { Move-Item -LiteralPath $target -Destination $backup -Force }
                    Copy-Item -LiteralPath $source -Destination $target -Force
                    if (Test-Path $backup) { Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue }
                    $replaced = $true
                    break
                } catch {
                    if ((Test-Path $backup) -and (-not (Test-Path $target))) {
                        Move-Item -LiteralPath $backup -Destination $target -Force -ErrorAction SilentlyContinue
                    }
                    Start-Sleep -Milliseconds 350
                }
            }

            if ($replaced) {
                Remove-Item -LiteralPath $source -Force -ErrorAction SilentlyContinue
                {{launchLine}}
            }

            Remove-Item -LiteralPath $selfScript -Force -ErrorAction SilentlyContinue
            """;

        File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        if (needsElevation)
        {
            psi.Verb = "runas";
        }

        try
        {
            Process.Start(psi);
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // User canceled UAC prompt
            TryDeleteFile(scriptPath);
            errorMessage = "Yönetici izni iptal edildi.";
            return false;
        }
        catch (Exception ex)
        {
            TryDeleteFile(scriptPath);
            errorMessage = $"Güncelleyici başlatılamadı: {ex.Message}";
            return false;
        }
    }

    public static void OpenReleasePage(string? url)
    {
        string target = !string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed) &&
                        parsed.Scheme == Uri.UriSchemeHttps
            ? parsed.AbsoluteUri
            : ReleasesPageFallbackUrl;

        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell open failure.
        }
    }

    private static void ValidateDownloadedExecutable(string filePath, long expectedSize)
    {
        var fi = new FileInfo(filePath);
        if (!fi.Exists || fi.Length < MinValidExeBytes)
        {
            throw new InvalidOperationException("İndirilen dosya geçersiz veya eksik görünüyor.");
        }

        if (expectedSize > 0 && fi.Length != expectedSize)
        {
            throw new InvalidOperationException("İndirilen dosya boyutu beklenenle eşleşmiyor.");
        }

        Span<byte> header = stackalloc byte[2];
        using (FileStream fs = File.OpenRead(filePath))
        {
            if (fs.Read(header) < 2 || header[0] != (byte)'M' || header[1] != (byte)'Z')
            {
                throw new InvalidOperationException("İndirilen dosya geçerli bir Windows uygulaması değil.");
            }
        }
    }

    private static bool IsDirectoryWritable(string directoryPath)
    {
        string probeFile = Path.Combine(directoryPath, $".shortcut-write-test-{Environment.ProcessId}.tmp");
        try
        {
            File.WriteAllText(probeFile, "ok");
            File.Delete(probeFile);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsTrustedDownloadUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        string host = uri.Host;
        return host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

    private static Version NormalizeVersion(Version v) =>
        new(
            Math.Max(0, v.Major),
            Math.Max(0, v.Minor),
            Math.Max(0, v.Build),
            Math.Max(0, v.Revision));

    private static string SanitizeFileName(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            if (char.IsLetterOrDigit(c) || c is '.' or '-' or '_')
            {
                sb.Append(c);
            }
        }

        return sb.Length > 0 ? sb.ToString() : "latest";
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup failure.
        }
    }
}

