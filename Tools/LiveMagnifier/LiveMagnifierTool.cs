using System.Windows;
using System.Windows.Input;
using Shortcut.Core;

namespace Shortcut.Tools.LiveMagnifier;

public sealed class LiveMagnifierTool : ITool
{
    private static MagnifierLensWindow? _lensWindow;
    private static MagnifierControlBarWindow? _controlBarWindow;
    private static bool _isClosing;

    public string Id => "live-magnifier";
    public string DisplayName => "Canlı Mercek";
    public string Subtitle => "Fareyi takip eden 1.5x–10x canlı büyüteç";
    public ToolCategory Category => ToolCategory.Ekran;
    public string IconText => "2x";
    public string AccentHex => "#38BDF8";
    public string SearchKeywords => "mercek buyutec magnifier zoom lens piksel ekran yakinlastir";
    public HotkeyDefinition DefaultHotkey { get; } = new(ModifierKeys.Control | ModifierKeys.Alt, Key.M);
    public ToolPresentationMode PresentationMode => ToolPresentationMode.Direct;

    public FrameworkElement CreateView(IToolHost host) => new FrameworkElement();

    public void OnShown() { }

    public bool HandleKeyDown(KeyEventArgs e) => false;

    public void ExecuteDirect(IToolHost host)
    {
        if (_lensWindow is not null || _controlBarWindow is not null)
        {
            CloseSession();
            return;
        }

        var lens = new MagnifierLensWindow();
        var bar = new MagnifierControlBarWindow(lens, CloseSession);

        lens.Closed += (_, _) => CloseSession();
        bar.Closed += (_, _) => CloseSession();

        _lensWindow = lens;
        _controlBarWindow = bar;

        lens.Show();
        bar.Show();
    }

    public static void CloseSession()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        try
        {
            MagnifierControlBarWindow? bar = _controlBarWindow;
            MagnifierLensWindow? lens = _lensWindow;
            _controlBarWindow = null;
            _lensWindow = null;

            bar?.Close();
            lens?.Close();
        }
        finally
        {
            _isClosing = false;
        }
    }
}

