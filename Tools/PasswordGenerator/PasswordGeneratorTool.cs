using System.Windows;
using System.Windows.Input;
using Shortcut.Core;

namespace Shortcut.Tools.PasswordGenerator;

public sealed class PasswordGeneratorTool(AppSettings settings, SettingsService settingsService) : ITool
{
    private PasswordGeneratorView? _view;

    public string Id => "password-generator";
    public string DisplayName => "Şifre Üretici";
    public string Subtitle => "Güvenli rastgele şifre";
    public ToolCategory Category => ToolCategory.Metinsel;
    public string IconText => "***";
    public string AccentHex => "#4F8CFF";
    public string SearchKeywords => "password sifre parola random guvenli";
    public HotkeyDefinition DefaultHotkey { get; } = new(ModifierKeys.Control | ModifierKeys.Alt, Key.P);
    public ToolPresentationMode PresentationMode => ToolPresentationMode.Window;
    public ToolWindowSize WindowSize { get; } = new(Width: 480, Height: 386, MinWidth: 430, MinHeight: 350);

    public FrameworkElement CreateView(IToolHost host)
    {
        _view ??= new PasswordGeneratorView(host, settings, settingsService);
        return _view;
    }

    public void OnShown() => _view?.OnShown();

    public bool HandleKeyDown(KeyEventArgs e) => _view?.HandleKeyDown(e) ?? false;
}

