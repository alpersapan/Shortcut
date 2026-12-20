using System.Windows;
using System.Windows.Input;
using Shortcut.Core;

namespace Shortcut.Tools.ScreenCapture;

public sealed class ScreenCaptureTool : ITool
{
    private ScreenCaptureView? _view;

    public string Id => "screen-capture";
    public string DisplayName => "Ekran Alıntısı";
    public string Subtitle => "Yakalama, sansür, çizim, sabitleme ve dışa aktarma";
    public ToolCategory Category => ToolCategory.Gorsel;
    public string IconText => "CAP";
    public string AccentHex => "#A78BFA";
    public string SearchKeywords => "ekran alintisi screenshot snip capture sansur blur ok cizim pin sabitle gorsel resim png jpg ico base64";
    public HotkeyDefinition DefaultHotkey { get; } = new(ModifierKeys.Control | ModifierKeys.Alt, Key.S);
    public ToolPresentationMode PresentationMode => ToolPresentationMode.Window;
    public ToolWindowSize WindowSize { get; } = new(Width: 1080, Height: 680, MinWidth: 820, MinHeight: 540);

    public FrameworkElement CreateView(IToolHost host)
    {
        _view ??= new ScreenCaptureView(host);
        return _view;
    }

    public void OnShown() => _view?.OnShown();

    public void OnHidden() => _view?.OnHidden();

    public Task<bool> CaptureRegionDirectAsync(bool waitBeforeCapture) =>
        _view?.CaptureRegionDirectAsync(waitBeforeCapture) ?? Task.FromResult(false);

    public bool HandleKeyDown(KeyEventArgs e) => _view?.HandleKeyDown(e) ?? false;
}

