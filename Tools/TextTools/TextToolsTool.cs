using System.Windows;
using System.Windows.Input;
using Shortcut.Core;

namespace Shortcut.Tools.TextTools;

public sealed class TextToolsTool : ITool
{
    private TextToolsView? _view;

    public string Id => "text-tools";
    public string DisplayName => "Metin Aracı";
    public string Subtitle => "Harf dönüşümü, satır temizliği, Liste → SQL ve bul/değiştir";
    public string IconText => "Aa";
    public string AccentHex => "#F472B6";
    public ToolCategory Category => ToolCategory.Metinsel;
    public string SearchKeywords => "metin text harf buyuk kucuk sql in liste tekillestir satir bul degistir camel snake";

    public HotkeyDefinition DefaultHotkey { get; } =
        new(ModifierKeys.Control | ModifierKeys.Alt, Key.T);

    public ToolPresentationMode PresentationMode => ToolPresentationMode.Window;

    public ToolWindowSize WindowSize { get; } = new(
        Width: 1020,
        Height: 660,
        MinWidth: 760,
        MinHeight: 480);

    public FrameworkElement CreateView(IToolHost host)
    {
        _view ??= new TextToolsView(host);
        return _view;
    }

    public void OnShown() => _view?.OnShown();

    public bool HandleKeyDown(KeyEventArgs e) => _view?.HandleKeyDown(e) ?? false;
}

