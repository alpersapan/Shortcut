using System.Windows;
using System.Windows.Input;
using Shortcut.Core;

namespace Shortcut.Tools.JsonViewer;

public sealed class JsonViewerTool : ITool
{
    private JsonViewerView? _view;

    public string Id => "json-viewer";
    public string DisplayName => "JSON Görüntüleyici";
    public string Subtitle => "Biçimlendirme, doğrulama ve ağaç görünümü";
    public ToolCategory Category => ToolCategory.Goruntuleyici;
    public string IconText => "{}";
    public string AccentHex => "#34D399";
    public string SearchKeywords => "json format pretty minify jsonpath agac api rest";
    public HotkeyDefinition DefaultHotkey { get; } = new(ModifierKeys.Control | ModifierKeys.Alt, Key.F, Key.J);
    public ToolPresentationMode PresentationMode => ToolPresentationMode.Window;
    public ToolWindowSize WindowSize { get; } = new(Width: 1020, Height: 680, MinWidth: 720, MinHeight: 480);

    public FrameworkElement CreateView(IToolHost host)
    {
        _view ??= new JsonViewerView(host);
        return _view;
    }

    public void OnShown() => _view?.OnShown();

    public bool HandleKeyDown(KeyEventArgs e) => _view?.HandleKeyDown(e) ?? false;
}

