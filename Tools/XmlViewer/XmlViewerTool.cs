using System.Windows;
using System.Windows.Input;
using Shortcut.Core;

namespace Shortcut.Tools.XmlViewer;

public sealed class XmlViewerTool : ITool
{
    private XmlViewerView? _view;

    public string Id => "xml-viewer";
    public string DisplayName => "XML Görüntüleyici";
    public string Subtitle => "Biçimlendirme, doğrulama ve ağaç görünümü";
    public ToolCategory Category => ToolCategory.Goruntuleyici;
    public string IconText => "</>";
    public string AccentHex => "#38BDF8";
    public string SearchKeywords => "xml format pretty minify xpath agac tree dogrula";
    public HotkeyDefinition DefaultHotkey { get; } = new(ModifierKeys.Control | ModifierKeys.Alt, Key.F, Key.X);
    public ToolPresentationMode PresentationMode => ToolPresentationMode.Window;
    public ToolWindowSize WindowSize { get; } = new(Width: 1020, Height: 680, MinWidth: 720, MinHeight: 480);

    public FrameworkElement CreateView(IToolHost host)
    {
        _view ??= new XmlViewerView(host);
        return _view;
    }

    public void OnShown() => _view?.OnShown();

    public bool HandleKeyDown(KeyEventArgs e) => _view?.HandleKeyDown(e) ?? false;
}

