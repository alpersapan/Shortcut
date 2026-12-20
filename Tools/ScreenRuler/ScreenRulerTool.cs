using System.Windows;
using System.Windows.Input;
using Shortcut.Core;

namespace Shortcut.Tools.ScreenRuler;

public sealed class ScreenRulerTool : ITool
{
    private ScreenRulerOverlayWindow? _activeOverlay;

    public string Id => "screen-ruler";
    public string DisplayName => "Ekran Cetveli";
    public string Subtitle => "Ekranda piksel boyut ve boşluk ölçümü";
    public ToolCategory Category => ToolCategory.Gorsel;
    public string IconText => "PX";
    public string AccentHex => "#38BDF8";
    public string SearchKeywords => "ruler cetvel piksel pixel olcum olc mesafe boyut screen";
    public HotkeyDefinition DefaultHotkey { get; } = new(ModifierKeys.Control | ModifierKeys.Alt, Key.R);
    public ToolPresentationMode PresentationMode => ToolPresentationMode.Direct;

    public FrameworkElement CreateView(IToolHost host) => new FrameworkElement();

    public void OnShown() { }

    public bool HandleKeyDown(KeyEventArgs e) => false;

    public void ExecuteDirect(IToolHost host)
    {
        if (_activeOverlay is not null)
        {
            _activeOverlay.Close();
            return;
        }

        try
        {
            var overlay = new ScreenRulerOverlayWindow(host);
            overlay.Closed += (_, _) => _activeOverlay = null;
            _activeOverlay = overlay;
            overlay.Show();
        }
        catch
        {
            // Screen capture can fail transiently on UAC/secure desktop transitions.
            _activeOverlay = null;
        }
    }
}

