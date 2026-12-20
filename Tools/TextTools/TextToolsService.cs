using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Shortcut.Tools.TextTools;

public sealed record TextStatistics(
    int CharCount,
    int CharCountNoSpaces,
    int WordCount,
    int LineCount,
    int UniqueLineCount);

public sealed record TextTransformResult(
    string Text,
    string Summary);

public static class TextToolsService
{
    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly JsonSerializerOptions JsonArrayOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static TextStatistics Analyze(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new TextStatistics(0, 0, 0, 0, 0);
        }

        int charCount = text.Length;
        int noSpaces = 0;
        int words = 0;
        bool inWord = false;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (!char.IsWhiteSpace(c))
            {
                noSpaces++;
                if (!inWord)
                {
                    words++;
                    inWord = true;
                }
            }
            else
            {
                inWord = false;
            }
        }

        string[] lines = SplitLines(text);
        var unique = new HashSet<string>(lines.Where(l => !string.IsNullOrWhiteSpace(l)), StringComparer.Ordinal);
        return new TextStatistics(charCount, noSpaces, words, lines.Length, unique.Count);
    }

    // --- 1. Case & Naming Conversions (tr-TR aware) ---

    public static TextTransformResult ToUpperTurkish(string text) =>
        new(text.ToUpper(TurkishCulture), "BÜYÜK HARF uygulandı ✓");

    public static TextTransformResult ToLowerTurkish(string text) =>
        new(text.ToLower(TurkishCulture), "küçük harf uygulandı ✓");

    public static TextTransformResult ToTitleCaseTurkish(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new(text, "Baş Harfler uygulandı ✓");
        }

        var sb = new StringBuilder(text.Length);
        bool startOfWord = true;
        foreach (char c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(startOfWord ? char.ToUpper(c, TurkishCulture) : char.ToLower(c, TurkishCulture));
                startOfWord = false;
            }
            else
            {
                sb.Append(c);
                startOfWord = true;
            }
        }

        return new(sb.ToString(), "Baş Harfler uygulandı ✓");
    }

    public static TextTransformResult ToSentenceCaseTurkish(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new(text, "Cümle düzeni uygulandı ✓");
        }

        var sb = new StringBuilder(text.Length);
        bool capitalizeNext = true;

        foreach (char c in text)
        {
            if (char.IsLetter(c))
            {
                sb.Append(capitalizeNext ? char.ToUpper(c, TurkishCulture) : char.ToLower(c, TurkishCulture));
                capitalizeNext = false;
            }
            else
            {
                sb.Append(c);
                if (c is '.' or '!' or '?' or '\n')
                {
                    capitalizeNext = true;
                }
            }
        }

        return new(sb.ToString(), "Cümle düzeni uygulandı ✓");
    }

    public static TextTransformResult ToCamelCase(string text) =>
        new(TransformPerLine(text, line =>
        {
            List<string> words = ExtractIdentifierWords(line);
            if (words.Count == 0) return string.Empty;
            var sb = new StringBuilder();
            for (int i = 0; i < words.Count; i++)
            {
                string lower = words[i].ToLowerInvariant();
                sb.Append(i == 0 ? lower : CapitalizeFirstInvariant(lower));
            }

            return sb.ToString();
        }), "camelCase uygulandı ✓");

    public static TextTransformResult ToPascalCase(string text) =>
        new(TransformPerLine(text, line =>
        {
            List<string> words = ExtractIdentifierWords(line);
            if (words.Count == 0) return string.Empty;
            var sb = new StringBuilder();
            foreach (string w in words)
            {
                sb.Append(CapitalizeFirstInvariant(w.ToLowerInvariant()));
            }

            return sb.ToString();
        }), "PascalCase uygulandı ✓");

    public static TextTransformResult ToSnakeCase(string text) =>
        new(TransformPerLine(text, line =>
            string.Join("_", ExtractIdentifierWords(line).Select(w => w.ToLowerInvariant()))),
            "snake_case uygulandı ✓");

    public static TextTransformResult ToKebabCase(string text) =>
        new(TransformPerLine(text, line =>
            string.Join("-", ExtractIdentifierWords(line).Select(w => w.ToLowerInvariant()))),
            "kebab-case uygulandı ✓");

    // --- 2. Line & Cleanup Operations ---

    public static TextTransformResult RemoveDuplicateLines(string text)
    {
        string[] lines = SplitLines(text);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var kept = new List<string>(lines.Length);
        int removed = 0;

        foreach (string line in lines)
        {
            if (seen.Add(line))
            {
                kept.Add(line);
            }
            else
            {
                removed++;
            }
        }

        string msg = removed == 0
            ? "Tekrar eden satır yok"
            : $"{removed} tekrar satır kaldırıldı ✓";
        return new(JoinLines(kept), msg);
    }

    public static TextTransformResult RemoveEmptyLines(string text)
    {
        string[] lines = SplitLines(text);
        List<string> kept = lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        int removed = lines.Length - kept.Count;
        string msg = removed == 0 ? "Boş satır yok" : $"{removed} boş satır silindi ✓";
        return new(JoinLines(kept), msg);
    }

    public static TextTransformResult TrimLines(string text)
    {
        string[] lines = SplitLines(text);
        return new(JoinLines(lines.Select(l => l.Trim())), "Satır kenar boşlukları kırpıldı ✓");
    }

    public static TextTransformResult CollapseSpaces(string text)
    {
        string[] lines = SplitLines(text);
        var result = lines.Select(line => Regex.Replace(line.Trim(), @"[ \t]{2,}", " "));
        return new(JoinLines(result), "Fazla boşluklar teke indirildi ✓");
    }

    public static TextTransformResult SortLines(string text, bool descending)
    {
        string[] lines = SplitLines(text);
        StringComparer cmp = StringComparer.Create(TurkishCulture, ignoreCase: true);
        IEnumerable<string> sorted = descending
            ? lines.OrderByDescending(l => l, cmp).ThenByDescending(l => l, StringComparer.Ordinal)
            : lines.OrderBy(l => l, cmp).ThenBy(l => l, StringComparer.Ordinal);

        return new(JoinLines(sorted), descending ? "Satırlar Z→A sıralandı ✓" : "Satırlar A→Z sıralandı ✓");
    }

    public static TextTransformResult ReverseLines(string text)
    {
        string[] lines = SplitLines(text);
        Array.Reverse(lines);
        return new(JoinLines(lines), "Satır sırası ters çevrildi ✓");
    }

    public static TextTransformResult AddLineNumbers(string text)
    {
        string[] lines = SplitLines(text);
        var numbered = lines.Select((line, i) => $"{i + 1}. {line}");
        return new(JoinLines(numbered), "Satır numaraları eklendi ✓");
    }

    // --- 3. List <-> SQL & Format Conversions ---

    public static TextTransformResult ToSqlInQuoted(string text)
    {
        List<string> items = ExtractNonEmptyTrimmedLines(text);
        if (items.Count == 0)
        {
            return new(text, "Dönüştürülecek satır bulunamadı");
        }

        string joined = string.Join(", ", items.Select(item => $"'{item.Replace("'", "''", StringComparison.Ordinal)}'"));
        return new($"({joined})", $"{items.Count} öğe SQL IN ('...') yapıldı ✓");
    }

    public static TextTransformResult ToSqlInNumeric(string text)
    {
        List<string> items = ExtractNonEmptyTrimmedLines(text);
        if (items.Count == 0)
        {
            return new(text, "Dönüştürülecek satır bulunamadı");
        }

        string joined = string.Join(", ", items);
        return new($"({joined})", $"{items.Count} öğe SQL IN (...) yapıldı ✓");
    }

    public static TextTransformResult JoinWithSeparator(string text, string separator)
    {
        List<string> items = ExtractNonEmptyTrimmedLines(text);
        if (items.Count == 0)
        {
            return new(text, "Birleştirilecek satır bulunamadı");
        }

        return new(string.Join(separator, items), $"{items.Count} satır '{separator.Trim()}' ile birleştirildi ✓");
    }

    public static TextTransformResult SplitToLines(string text)
    {
        string trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return new(text, "Bölünecek metin boş");
        }

        // Strip outer SQL IN (...) or JSON [...] brackets if present
        if ((trimmed.StartsWith('(') && trimmed.EndsWith(')')) ||
            (trimmed.StartsWith('[') && trimmed.EndsWith(']')))
        {
            trimmed = trimmed[1..^1].Trim();
        }

        // Pick dominant delimiter (comma, semicolon, or pipe)
        char delimiter = ',';
        int commas = trimmed.Count(c => c == ',');
        int semis = trimmed.Count(c => c == ';');
        int pipes = trimmed.Count(c => c == '|');
        if (semis > commas && semis >= pipes) delimiter = ';';
        else if (pipes > commas && pipes > semis) delimiter = '|';

        List<string> parts = SplitRespectingQuotes(trimmed, delimiter)
            .Select(CleanQuotedToken)
            .Where(s => s.Length > 0)
            .ToList();

        return new(JoinLines(parts), $"{parts.Count} satıra bölündü ✓");
    }

    public static TextTransformResult ToJsonArray(string text)
    {
        List<string> items = ExtractNonEmptyTrimmedLines(text);
        if (items.Count == 0)
        {
            return new("[]", "Boş JSON dizisi");
        }

        string json = JsonSerializer.Serialize(items, JsonArrayOptions);
        return new(json, $"{items.Count} öğe JSON dizisi yapıldı ✓");
    }

    // --- 4. Find & Replace ---

    public static TextTransformResult ReplaceAll(
        string text,
        string findPattern,
        string replacement,
        bool caseSensitive,
        bool useRegex)
    {
        if (string.IsNullOrEmpty(findPattern))
        {
            return new(text, "Aranacak metni girin");
        }

        if (useRegex)
        {
            RegexOptions opts = caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase;
            var regex = new Regex(findPattern, opts, TimeSpan.FromSeconds(2));
            int count = 0;
            string result = regex.Replace(text, m =>
            {
                count++;
                return m.Result(replacement);
            });

            string msg = count == 0 ? "Eşleşme bulunamadı" : $"{count} eşleşme değiştirildi ✓";
            return new(result, msg);
        }

        StringComparison cmp = caseSensitive ? StringComparison.Ordinal : StringComparison.CurrentCultureIgnoreCase;
        int matchCount = 0;
        var sb = new StringBuilder(text.Length);
        int pos = 0;

        while (pos < text.Length)
        {
            int found = text.IndexOf(findPattern, pos, cmp);
            if (found < 0)
            {
                sb.Append(text, pos, text.Length - pos);
                break;
            }

            sb.Append(text, pos, found - pos);
            sb.Append(replacement);
            matchCount++;
            pos = found + findPattern.Length;
        }

        string summary = matchCount == 0 ? "Eşleşme bulunamadı" : $"{matchCount} eşleşme değiştirildi ✓";
        return new(sb.ToString(), summary);
    }

    // --- Helpers ---

    private static string[] SplitLines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

    private static string JoinLines(IEnumerable<string> lines) =>
        string.Join(Environment.NewLine, lines);

    private static List<string> ExtractNonEmptyTrimmedLines(string text) =>
        SplitLines(text)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();

    private static string TransformPerLine(string text, Func<string, string> lineTransform)
    {
        string[] lines = SplitLines(text);
        return JoinLines(lines.Select(l => string.IsNullOrWhiteSpace(l) ? string.Empty : lineTransform(l)));
    }

    private static string CapitalizeFirstInvariant(string word) =>
        word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];

    private static List<string> ExtractIdentifierWords(string input)
    {
        var words = new List<string>();
        var current = new StringBuilder();

        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (!char.IsLetterOrDigit(c))
            {
                if (current.Length > 0)
                {
                    words.Add(current.ToString());
                    current.Clear();
                }

                continue;
            }

            // Split camelCase / PascalCase boundaries (e.g. orderId -> order, Id; HTMLParser -> HTML, Parser)
            if (current.Length > 0 && char.IsUpper(c))
            {
                char prev = current[^1];
                bool prevIsLowerOrDigit = char.IsLower(prev) || char.IsDigit(prev);
                bool nextIsLower = i + 1 < input.Length && char.IsLower(input[i + 1]);
                if (prevIsLowerOrDigit || (char.IsUpper(prev) && nextIsLower))
                {
                    words.Add(current.ToString());
                    current.Clear();
                }
            }

            current.Append(c);
        }

        if (current.Length > 0)
        {
            words.Add(current.ToString());
        }

        return words;
    }

    private static List<string> SplitRespectingQuotes(string input, char delimiter)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        char? quote = null;

        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (quote.HasValue)
            {
                if (c == quote.Value)
                {
                    if (i + 1 < input.Length && input[i + 1] == quote.Value)
                    {
                        current.Append(c);
                        i++;
                        continue;
                    }

                    quote = null;
                }

                current.Append(c);
            }
            else
            {
                if (c is '\'' or '"')
                {
                    quote = c;
                    current.Append(c);
                }
                else if (c == delimiter || c == '\n' || c == '\r')
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
                else
                {
                    current.Append(c);
                }
            }
        }

        result.Add(current.ToString());
        return result;
    }

    private static string CleanQuotedToken(string raw)
    {
        string t = raw.Trim();
        if (t.Length >= 2 && ((t[0] == '\'' && t[^1] == '\'') || (t[0] == '"' && t[^1] == '"')))
        {
            char q = t[0];
            t = t[1..^1];
            if (q == '\'')
            {
                t = t.Replace("''", "'", StringComparison.Ordinal);
            }
            else
            {
                t = t.Replace("\\\"", "\"", StringComparison.Ordinal);
            }
        }

        return t.Trim();
    }
}
