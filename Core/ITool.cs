using System.Windows;
using System.Windows.Input;

namespace Shortcut.Core;

public enum ToolPresentationMode
{
    TrayPopup,
    Window,
    Direct
}

public enum ToolCategory
{
    Metinsel = 0,
    Gorsel = 1,
    Ekran = 2,
    Goruntuleyici = 3
}

public static class ToolCategoryMetadata
{
    public static string GetDisplayName(this ToolCategory category) => category switch
    {
        ToolCategory.Metinsel => "Metinsel",
        ToolCategory.Gorsel => "Görsel",
        ToolCategory.Ekran => "Ekran",
        ToolCategory.Goruntuleyici => "Görüntüleyici",
        _ => category.ToString()
    };

    public static string GetIcon(this ToolCategory category) => category switch
    {
        ToolCategory.Metinsel => "✎",
        ToolCategory.Gorsel => "🎨",
        ToolCategory.Ekran => "🖥",
        ToolCategory.Goruntuleyici => "⟨/⟩",
        _ => "•"
    };

    public static string GetStorageKey(this ToolCategory category) => category.ToString();
}

public sealed record ToolWindowSize(double Width, double Height, double MinWidth, double MinHeight)
{
    public static ToolWindowSize Default { get; } = new(960, 640, 680, 460);
}

public interface IToolHost
{
    void RequestClose();
    bool CopyTextAndClose(string text);
    bool CopyText(string text);
}

public interface ITool
{
    string Id { get; }
    string DisplayName { get; }
    string Subtitle { get; }
    ToolCategory Category { get; }
    string IconText { get; }
    string AccentHex { get; }
    string SearchKeywords { get; }
    HotkeyDefinition DefaultHotkey { get; }
    ToolPresentationMode PresentationMode { get; }
    ToolWindowSize WindowSize => ToolWindowSize.Default;

    FrameworkElement CreateView(IToolHost host);
    void OnShown();
    void OnHidden() { }
    bool HandleKeyDown(KeyEventArgs e);
    void ExecuteDirect(IToolHost host) { }
}
