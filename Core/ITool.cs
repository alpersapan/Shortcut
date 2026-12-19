using System.Windows;
using System.Windows.Input;

namespace Shortcut.Core;

public enum ToolPresentationMode
{
    TrayPopup,
    Window,
    Direct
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
    string IconText { get; }
    string AccentHex { get; }
    string SearchKeywords { get; }
    HotkeyDefinition DefaultHotkey { get; }
    ToolPresentationMode PresentationMode { get; }
    ToolWindowSize WindowSize => ToolWindowSize.Default;

    FrameworkElement CreateView(IToolHost host);
    void OnShown();
    bool HandleKeyDown(KeyEventArgs e);
    void ExecuteDirect(IToolHost host) { }
}
