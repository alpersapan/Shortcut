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

    public void EnsureDefaults()
    {
        Snippets ??= [];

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

