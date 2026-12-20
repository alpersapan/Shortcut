using System.Windows;
using System.Windows.Input;
using Shortcut.Core;

namespace Shortcut.Tools.PresentationPointer;

public sealed class PresentationPointerTool : ITool
{
    private static PresentationCanvasWindow? _canvasWindow;
    private static PresentationControlBarWindow? _controlBarWindow;
    private static bool _isClosing;

    public string Id => "presentation-pointer";
    public string DisplayName => "İşaretçi";
    public string Subtitle => "Ctrl ile konum ping'i, tıklama dalgası ve lazer kalem";
    public ToolCategory Category => ToolCategory.Ekran;
    public string IconText => "◎";
    public string AccentHex => "#FACC15";
    public string SearchKeywords => "sunum presentation ping isaret ctrl lazer laser pointer odak mouse fare halka ripple destek";
    public HotkeyDefinition DefaultHotkey { get; } = new(ModifierKeys.Control | ModifierKeys.Alt, Key.L);
    public ToolPresentationMode PresentationMode => ToolPresentationMode.Direct;

    public FrameworkElement CreateView(IToolHost host) => new FrameworkElement();

    public void OnShown() { }

    public bool HandleKeyDown(KeyEventArgs e) => false;

    public void ExecuteDirect(IToolHost host)
    {
        if (_canvasWindow is not null || _controlBarWindow is not null)
        {
            CloseSession();
            return;
        }

        var canvas = new PresentationCanvasWindow();
        var controlBar = new PresentationControlBarWindow(canvas, CloseSession);

        canvas.RequestExitDrawToPing += () => controlBar.SelectModeFromCode(PointerMode.KeyPing);
        canvas.RequestCloseAll += CloseSession;
        canvas.Closed += (_, _) => CloseSession();
        controlBar.Closed += (_, _) => CloseSession();

        _canvasWindow = canvas;
        _controlBarWindow = controlBar;

        canvas.Show();
        // Win32 guarantees owned windows stay above their owner in Z-order even when the fullscreen canvas is activated for LaserDraw.
        controlBar.Owner = canvas;
        controlBar.Show();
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
            PresentationControlBarWindow? bar = _controlBarWindow;
            PresentationCanvasWindow? canvas = _canvasWindow;
            _controlBarWindow = null;
            _canvasWindow = null;

            bar?.Close();
            canvas?.Close();
        }
        finally
        {
            _isClosing = false;
        }
    }
}
