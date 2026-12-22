using System.Windows;
using System.Windows.Input;
using Shortcut.Core;

namespace Shortcut.Tools.TextDiff;

public sealed class TextDiffTool : ITool
{
    private TextDiffView? _view;

    public string Id => "text-diff";
    public string DisplayName => "Metin Karşılaştırma";
    public string Subtitle => "Yan yana ve birleşik renkli metin, JSON ve XML farkı";
    public string IconText => "≠";
    public string AccentHex => "#A78BFA";
    public ToolCategory Category => ToolCategory.Goruntuleyici;
    public string SearchKeywords => "diff karsilastir karşılaştırma fark compare metin json xml kod";

    public HotkeyDefinition DefaultHotkey { get; } =
        new(ModifierKeys.Control | ModifierKeys.Alt, Key.F, Key.D);

    public ToolPresentationMode PresentationMode => ToolPresentationMode.Window;

    public ToolWindowSize WindowSize { get; } = new(
        Width: 1140,
        Height: 720,
        MinWidth: 760,
        MinHeight: 500);

    public FrameworkElement CreateView(IToolHost host)
    {
        _view ??= new TextDiffView(host);
        return _view;
    }

    public void OnShown() => _view?.OnShown();

    public void ReceiveIncomingContent(string content, string? sourceLabel = null) =>
        _view?.ReceiveIncomingContent(content, sourceLabel);

    public bool HandleKeyDown(KeyEventArgs e) => _view?.HandleKeyDown(e) ?? false;
}

