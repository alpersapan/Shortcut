using System.Globalization;
using System.Text.RegularExpressions;
using Shortcut.Tools.PasswordGenerator;

namespace Shortcut.Tools.TextExpander;

public sealed record ExpandedSnippetResult(
    string Text,
    int CaretIndex,
    int LeftArrowStepsBack);

public static partial class TextExpanderService
{
    private const string CaretMarker = "{imlec}";

    public static ExpandedSnippetResult Expand(
        string template,
        PasswordOptions passwordOptions,
        string? clipboardText = null,
        DateTime? nowOverride = null)
    {
        if (string.IsNullOrEmpty(template))
        {
            return new ExpandedSnippetResult(string.Empty, 0, 0);
        }

        DateTime now = nowOverride ?? DateTime.Now;
        string normalized = template.Replace("\r\n", "\n").Replace('\r', '\n');
        string normalizedClipboard = (clipboardText ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');

        string ResolveTokens(string segment) => TokenRegex().Replace(segment, match =>
        {
            string token = match.Value.ToLowerInvariant();
            return token switch
            {
                "{tarih}" => now.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
                "{saat}" => now.ToString("HH:mm", CultureInfo.InvariantCulture),
                "{pano}" => normalizedClipboard,
                "{sifre}" => PasswordGeneratorService.Generate(passwordOptions),
                _ => match.Value
            };
        });

        // Locate {imlec} in the template BEFORE substituting {pano} so literal "{imlec}" in clipboard text is preserved.
        int caretMarkerPos = normalized.IndexOf(CaretMarker, StringComparison.OrdinalIgnoreCase);
        if (caretMarkerPos < 0)
        {
            string resolved = ResolveTokens(normalized);
            return new ExpandedSnippetResult(resolved, resolved.Length, 0);
        }

        string beforeTemplate = normalized[..caretMarkerPos];
        string afterTemplate = normalized[(caretMarkerPos + CaretMarker.Length)..];
        afterTemplate = Regex.Replace(afterTemplate, Regex.Escape(CaretMarker), string.Empty, RegexOptions.IgnoreCase);

        string before = ResolveTokens(beforeTemplate);
        string after = ResolveTokens(afterTemplate);

        string finalText = before + after;
        // Count grapheme clusters (text elements) so emojis/surrogate pairs move 1 Left-Arrow step instead of 2.
        int stepsBack = new StringInfo(after).LengthInTextElements;

        return new ExpandedSnippetResult(finalText, before.Length, stepsBack);
    }

    public static string BuildPreviewText(
        string template,
        PasswordOptions passwordOptions,
        string? clipboardText = null,
        DateTime? nowOverride = null)
    {
        ExpandedSnippetResult result = Expand(template, passwordOptions, clipboardText, nowOverride);
        if (result.LeftArrowStepsBack > 0)
        {
            return result.Text.Insert(result.CaretIndex, "│");
        }

        return result.Text;
    }

    public static TextSnippet? FindMatch(
        IReadOnlyList<TextSnippet> snippets,
        string buffer,
        SnippetTriggerMode requiredMode)
    {
        if (string.IsNullOrEmpty(buffer))
        {
            return null;
        }

        TextSnippet? best = null;
        foreach (TextSnippet snippet in snippets)
        {
            if (!snippet.IsEnabled || snippet.TriggerMode != requiredMode)
            {
                continue;
            }

            string trigger = snippet.Trigger.Trim();
            if (trigger.Length == 0 || buffer.Length < trigger.Length)
            {
                continue;
            }

            if (buffer.EndsWith(trigger, StringComparison.CurrentCultureIgnoreCase))
            {
                if (best is null || trigger.Length > best.Trigger.Trim().Length)
                {
                    best = snippet;
                }
            }
        }

        return best;
    }

    [GeneratedRegex(@"\{(tarih|saat|pano|sifre)\}", RegexOptions.IgnoreCase)]
    private static partial Regex TokenRegex();
}

