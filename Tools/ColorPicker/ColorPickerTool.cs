using System.Windows;
using System.Windows.Input;
using Shortcut.Core;

namespace Shortcut.Tools.ColorPicker;

public sealed class ColorPickerTool(AppSettings settings, SettingsService settingsService) : ITool
{
    private ColorPickerView? _view;

    public string Id => "color-picker";
    public string DisplayName => "Renk Seçici";
    public string Subtitle => "Ekrandan renk seçici, HEX / RGB / HSL";
    public ToolCategory Category => ToolCategory.Gorsel;
    public string IconText => "#C";
    public string AccentHex => "#F472B6";
    public string SearchKeywords => "color renk picker eyedropper hex rgb hsl pipet ekran";
    public HotkeyDefinition DefaultHotkey { get; } = new(ModifierKeys.Control | ModifierKeys.Alt, Key.C);
    public ToolPresentationMode PresentationMode => ToolPresentationMode.Window;
    public ToolWindowSize WindowSize { get; } = new(Width: 500, Height: 640, MinWidth: 440, MinHeight: 520);

    public FrameworkElement CreateView(IToolHost host)
    {
        _view ??= new ColorPickerView(host, settings, settingsService);
        return _view;
    }

    public void OnShown() => _view?.OnShown();

    public bool HandleKeyDown(KeyEventArgs e) => _view?.HandleKeyDown(e) ?? false;
}

