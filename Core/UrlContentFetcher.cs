using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Shortcut.Core;

public enum UrlViewerKind
{
    Json,
    Xml,
    Html
}

public sealed record UrlFetchResult(
    bool Succeeded,
    string Content,
    string FinalUrl,
    string? ContentType,
    long BytesReceived,
    string? ErrorMessage = null);

public static partial class UrlContentFetcher
{
    public const int MaxResponseBytes = 10 * 1024 * 1024; // 10 MB safety limit
    public const int MaxRecentUrls = 10;
    private const int TimeoutSeconds = 15;

    private static readonly HttpClient SharedClient = CreateHttpClient();
    private static readonly object HistorySync = new();
    private static readonly JsonSerializerOptions HistoryJsonOptions = new() { WriteIndented = true };
    private static List<string>? _cachedRecentUrls;

    public static string HistoryFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Shortcut",
        "url-history.json");

    public static IReadOnlyList<string> GetRecentUrls(string? customPath = null)
    {
        lock (HistorySync)
        {
            if (customPath is null && _cachedRecentUrls is not null)
            {
                return [.. _cachedRecentUrls];
            }

            string path = customPath ?? HistoryFilePath;
            try
            {
                if (File.Exists(path))
                {
                    List<string>? loaded = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path));
                    List<string> valid = loaded?.Where(LooksLikeHttpUrl).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxRecentUrls).ToList() ?? [];
                    if (customPath is null)
                    {
                        _cachedRecentUrls = valid;
                    }

                    return [.. valid];
                }
            }
            catch
            {
                // Ignore corrupt history file.
            }

            if (customPath is null)
            {
                _cachedRecentUrls = [];
            }

            return [];
        }
    }

    public static void RecordRecentUrl(string url, string? customPath = null)
    {
        if (!LooksLikeHttpUrl(url))
        {
            return;
        }

        string trimmed = url.Trim();
        lock (HistorySync)
        {
            List<string> list = GetRecentUrls(customPath).ToList();
            list.RemoveAll(u => string.Equals(u, trimmed, StringComparison.OrdinalIgnoreCase));
            list.Insert(0, trimmed);
            if (list.Count > MaxRecentUrls)
            {
                list.RemoveRange(MaxRecentUrls, list.Count - MaxRecentUrls);
            }

            if (customPath is null)
            {
                _cachedRecentUrls = list;
            }

            string path = customPath ?? HistoryFilePath;
            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string temp = path + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(list, HistoryJsonOptions));
                File.Move(temp, path, overwrite: true);
            }
            catch
            {
                // Ignore IO failures on URL history save.
            }
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
        };

        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(TimeoutSeconds)
        };

        client.DefaultRequestHeaders.UserAgent.ParseAdd("Shortcut-Viewer/1.0 (+https://github.com/alpersapan/Shortcut)");
        return client;
    }

    public static bool LooksLikeHttpUrl(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2048)
        {
            return false;
        }

        string trimmed = text.Trim();
        if (trimmed.Contains('\n') || trimmed.Contains('\r') || trimmed.Any(char.IsWhiteSpace))
        {
            return false;
        }

        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
               !string.IsNullOrWhiteSpace(uri.Host);
    }

    public static bool TryNormalizeHttpUrl(string? raw, out Uri? uri, out string? errorMessage)
    {
        uri = null;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(raw))
        {
            errorMessage = "Lütfen bir web adresi (URL) girin.";
            return false;
        }

        string candidate = raw.Trim();
        if (candidate.Contains('\n') || candidate.Contains('\r') || candidate.Any(char.IsWhiteSpace))
        {
            errorMessage = "URL boşluk veya yeni satır içeremez.";
            return false;
        }

        // Reject explicit non-HTTP schemes like file://, javascript:, ftp:// before prepending anything
        int schemeSep = candidate.IndexOf("://", StringComparison.Ordinal);
        if (schemeSep > 0)
        {
            string scheme = candidate[..schemeSep];
            if (!scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
                !scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = "Güvenlik nedeniyle yalnızca http:// ve https:// adresleri desteklenir.";
                return false;
            }
        }
        else
        {
            bool isLocal = candidate.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) ||
                           candidate.StartsWith("127.0.0.1", StringComparison.Ordinal) ||
                           candidate.StartsWith("[::1]", StringComparison.Ordinal);
            candidate = (isLocal ? "http://" : "https://") + candidate;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(parsed.Host))
        {
            errorMessage = "Geçerli bir http:// veya https:// adresi girin.";
            return false;
        }

        uri = parsed;
        return true;
    }

    public static async Task<UrlFetchResult> FetchAsync(
        string rawUrl,
        UrlViewerKind kind,
        CancellationToken ct = default)
    {
        if (!TryNormalizeHttpUrl(rawUrl, out Uri? uri, out string? urlError) || uri is null)
        {
            return new UrlFetchResult(false, string.Empty, rawUrl.Trim(), null, 0, urlError);
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.ParseAdd(GetAcceptHeader(kind));

            using HttpResponseMessage response = await SharedClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                ct);

            string finalUrl = response.RequestMessage?.RequestUri?.AbsoluteUri ?? uri.AbsoluteUri;
            string? mediaType = response.Content.Headers.ContentType?.MediaType;

            if (!response.IsSuccessStatusCode)
            {
                string reason = string.IsNullOrWhiteSpace(response.ReasonPhrase) ? string.Empty : $" ({response.ReasonPhrase})";
                return new UrlFetchResult(
                    false,
                    string.Empty,
                    finalUrl,
                    mediaType,
                    0,
                    $"HTTP {(int)response.StatusCode}{reason} hatası döndü.");
            }

            if (IsObviouslyBinaryContentType(mediaType))
            {
                return new UrlFetchResult(
                    false,
                    string.Empty,
                    finalUrl,
                    mediaType,
                    0,
                    $"Bu bağlantı metin yerine ikili içerik ({mediaType}) döndürüyor.");
            }

            long? contentLength = response.Content.Headers.ContentLength;
            if (contentLength.HasValue && contentLength.Value > MaxResponseBytes)
            {
                return new UrlFetchResult(
                    false,
                    string.Empty,
                    finalUrl,
                    mediaType,
                    contentLength.Value,
                    $"Yanıt boyutu ({contentLength.Value / (1024.0 * 1024.0):F1} MB) maksimum 10 MB sınırını aşıyor.");
            }

            await using Stream stream = await response.Content.ReadAsStreamAsync(ct);
            using var ms = new MemoryStream(contentLength is > 0 and <= MaxResponseBytes ? (int)contentLength.Value : 16384);

            byte[] buffer = new byte[32768];
            long totalRead = 0;
            int bytesRead;

            while ((bytesRead = await stream.ReadAsync(buffer, ct)) > 0)
            {
                totalRead += bytesRead;
                if (totalRead > MaxResponseBytes)
                {
                    return new UrlFetchResult(
                        false,
                        string.Empty,
                        finalUrl,
                        mediaType,
                        totalRead,
                        "Yanıt boyutu 10 MB sınırını aştığı için durduruldu.");
                }

                ms.Write(buffer, 0, bytesRead);
            }

            byte[] rawBytes = ms.ToArray();
            Encoding encoding = ResolveCharsetEncoding(response.Content.Headers.ContentType);
            string text = DecodeBytes(rawBytes, encoding);

            return new UrlFetchResult(true, text, finalUrl, mediaType, rawBytes.LongLength);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new UrlFetchResult(false, string.Empty, uri.AbsoluteUri, null, 0, "İstek zaman aşımına uğradı (15 sn).");
        }
        catch (OperationCanceledException)
        {
            return new UrlFetchResult(false, string.Empty, uri.AbsoluteUri, null, 0, "İstek iptal edildi.");
        }
        catch (HttpRequestException ex)
        {
            return new UrlFetchResult(false, string.Empty, uri.AbsoluteUri, null, 0, $"Bağlantı hatası: {ex.Message}");
        }
        catch (Exception ex)
        {
            return new UrlFetchResult(false, string.Empty, uri.AbsoluteUri, null, 0, $"Beklenmeyen hata: {ex.Message}");
        }
    }

    /// <summary>
    /// Injects a &lt;base href="..."&gt; tag for WebView2 HTML preview when loaded from a remote URL
    /// so relative CSS/JS/image paths continue to resolve without altering the left source editor.
    /// </summary>
    public static string InjectHtmlBaseHref(string html, string? sourceUrl)
    {
        if (string.IsNullOrWhiteSpace(html) ||
            string.IsNullOrWhiteSpace(sourceUrl) ||
            !LooksLikeHttpUrl(sourceUrl) ||
            BaseTagRegex().IsMatch(html))
        {
            return html;
        }

        string encodedHref = System.Net.WebUtility.HtmlEncode(sourceUrl);
        string baseTag = $"<base href=\"{encodedHref}\">";

        Match headOpen = HeadOpenTagRegex().Match(html);
        if (headOpen.Success)
        {
            int insertAt = headOpen.Index + headOpen.Length;
            return string.Concat(html.AsSpan(0, insertAt), $"{Environment.NewLine}  {baseTag}", html.AsSpan(insertAt));
        }

        Match htmlOpen = HtmlOpenTagRegex().Match(html);
        if (htmlOpen.Success)
        {
            int insertAt = htmlOpen.Index + htmlOpen.Length;
            return string.Concat(html.AsSpan(0, insertAt), $"{Environment.NewLine}<head>{baseTag}</head>", html.AsSpan(insertAt));
        }

        return $"{baseTag}{Environment.NewLine}{html}";
    }

    private static string GetAcceptHeader(UrlViewerKind kind) => kind switch
    {
        UrlViewerKind.Json => "application/json, text/plain;q=0.8, */*;q=0.5",
        UrlViewerKind.Xml => "application/xml, text/xml, application/rss+xml, application/atom+xml, */*;q=0.5",
        UrlViewerKind.Html => "text/html, application/xhtml+xml, */*;q=0.5",
        _ => "*/*"
    };

    private static bool IsObviouslyBinaryContentType(string? mediaType)
    {
        if (string.IsNullOrWhiteSpace(mediaType))
        {
            return false;
        }

        string lower = mediaType.Trim().ToLowerInvariant();
        if (lower.StartsWith("image/") && !lower.Contains("svg"))
        {
            return true;
        }

        return lower.StartsWith("video/") ||
               lower.StartsWith("audio/") ||
               lower is "application/pdf" or "application/zip" or "application/octet-stream" or
               "application/x-msdownload" or "application/vnd.ms-excel" or "font/woff2";
    }

    private static Encoding ResolveCharsetEncoding(MediaTypeHeaderValue? contentType)
    {
        string? charset = contentType?.CharSet?.Trim().Trim('"');
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try
            {
                return Encoding.GetEncoding(charset);
            }
            catch
            {
                // Fall back to UTF-8 below.
            }
        }

        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    }

    private static string DecodeBytes(byte[] rawBytes, Encoding fallbackEncoding)
    {
        if (rawBytes.Length == 0)
        {
            return string.Empty;
        }

        using var ms = new MemoryStream(rawBytes);
        using var reader = new StreamReader(ms, fallbackEncoding, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    [GeneratedRegex(@"<base\b[^>]*\bhref\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BaseTagRegex();

    [GeneratedRegex(@"<head\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeadOpenTagRegex();

    [GeneratedRegex(@"<html\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HtmlOpenTagRegex();
}
