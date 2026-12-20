using System.Windows;
using System.Windows.Input;
using Shortcut.Core;

namespace Shortcut.Tools.HtmlViewer;

public sealed class HtmlViewerTool : ITool
{
    private HtmlViewerView? _view;

    public string Id => "html-viewer";
    public string DisplayName => "HTML Görüntüleyici";
    public string Subtitle => "Canlı tarayıcı önizleme ve biçimlendirme";
    public ToolCategory Category => ToolCategory.Goruntuleyici;
    public string IconText => "H5";
    public string AccentHex => "#FB923C";
    public string SearchKeywords => "html web onizleme preview tarayici browser format pretty minify dom";
    public HotkeyDefinition DefaultHotkey { get; } = new(ModifierKeys.Control | ModifierKeys.Alt, Key.F, Key.H);
    public ToolPresentationMode PresentationMode => ToolPresentationMode.Window;
    public ToolWindowSize WindowSize { get; } = new(Width: 1020, Height: 680, MinWidth: 720, MinHeight: 480);

    public FrameworkElement CreateView(IToolHost host)
    {
        _view ??= new HtmlViewerView(host);
        return _view;
    }

    public void OnShown() => _view?.OnShown();

    public void OnHidden() => _view?.OnHidden();

    public bool HandleKeyDown(KeyEventArgs e) => _view?.HandleKeyDown(e) ?? false;
}

