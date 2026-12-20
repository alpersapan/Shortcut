using System.Windows;
using System.Windows.Input;
using Shortcut.Core;

namespace Shortcut.Tools.TextExpander;

public sealed class TextExpanderTool(
    AppSettings settings,
    SettingsService settingsService,
    TextExpanderEngine engine) : ITool
{
    private TextExpanderView? _view;

    public string Id => "text-expander";
    public string DisplayName => "Kısa Kod Genişletici";
    public string Subtitle => ";mail, ;tarih, ;pw gibi akıllı metin kısayolları";
    public ToolCategory Category => ToolCategory.Metinsel;
    public string IconText => ";T";
    public string AccentHex => "#22D3EE";
    public string SearchKeywords => "text expander kisa kod snippet sablon otomatik yazma metin tarih pano sifre imza iban";
    public HotkeyDefinition DefaultHotkey { get; } = new(ModifierKeys.Control | ModifierKeys.Alt, Key.E);
    public ToolPresentationMode PresentationMode => ToolPresentationMode.Window;
    public ToolWindowSize WindowSize { get; } = new(Width: 880, Height: 600, MinWidth: 740, MinHeight: 520);

    public FrameworkElement CreateView(IToolHost host)
    {
        _view ??= new TextExpanderView(host, settings, settingsService, engine);
        return _view;
    }

    public void OnShown() => _view?.OnShown();

    public bool HandleKeyDown(KeyEventArgs e) => _view?.HandleKeyDown(e) ?? false;
}

