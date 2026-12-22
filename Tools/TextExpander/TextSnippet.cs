namespace Shortcut.Tools.TextExpander;

public enum SnippetTriggerMode
{
    OnDelimiter,
    Immediate
}

public sealed class TextSnippet
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Trigger { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public SnippetTriggerMode TriggerMode { get; set; } = SnippetTriggerMode.OnDelimiter;
    public int UsageCount { get; set; }
}

public sealed class TextExpanderSettings
{
    public bool IsEnabled { get; set; } = true;
    public bool InitializedDefaults { get; set; }
    public List<TextSnippet> Snippets { get; set; } = [];
    public List<string> ExcludedProcesses { get; set; } = [];

    public bool IsProcessExcluded(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName) || ExcludedProcesses is not { Count: > 0 })
        {
            return false;
        }

        string clean = StripExeSuffix(processName.Trim());
        foreach (string entry in ExcludedProcesses)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                continue;
            }

            if (string.Equals(clean, StripExeSuffix(entry.Trim()), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static List<string> ParseExcludedProcesses(string? rawCsv)
    {
        if (string.IsNullOrWhiteSpace(rawCsv))
        {
            return [];
        }

        return rawCsv
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(StripExeSuffix)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string StripExeSuffix(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    public void EnsureDefaults()
    {
        Snippets ??= [];
        ExcludedProcesses ??= [];

        if (InitializedDefaults)
        {
            return;
        }

        InitializedDefaults = true;

        if (Snippets.Count == 0)
        {
            Snippets.AddRange(
            [
                new TextSnippet
                {
                    Trigger = ";tarih",
                    Content = "{tarih}",
                    TriggerMode = SnippetTriggerMode.OnDelimiter
                },
                new TextSnippet
                {
                    Trigger = ";saat",
                    Content = "{saat}",
                    TriggerMode = SnippetTriggerMode.OnDelimiter
                },
                new TextSnippet
                {
                    Trigger = ";pw",
                    Content = "{sifre}",
                    TriggerMode = SnippetTriggerMode.OnDelimiter
                },
                new TextSnippet
                {
                    Trigger = ";slm",
                    Content = "Merhaba {imlec},\n\nİyi çalışmalar.",
                    TriggerMode = SnippetTriggerMode.OnDelimiter
                }
            ]);
        }
    }
}

