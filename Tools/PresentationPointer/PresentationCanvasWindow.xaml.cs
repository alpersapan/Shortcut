using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace Shortcut.Tools.PresentationPointer;

public partial class PresentationCanvasWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int VkLButton = 0x01;
    private const int VkRButton = 0x02;
    private const int VkControl = 0x11;
    private const int VkLControl = 0xA2;
    private const int VkRControl = 0xA3;

    private readonly Drawing.Rectangle _virtualScreen;
    private readonly DispatcherTimer _trackingTimer;

    private IntPtr _hwnd;
    private double _dpiScaleX = 1.0;
    private double _dpiScaleY = 1.0;

    private PointerMode _mode = PointerMode.KeyPing;
    private Color _accentColor = Color.FromRgb(250, 204, 21);
    private bool _fadeLaserStrokes = true;

    private bool _wasLeftDown;
    private bool _wasRightDown;

    // Solo-Ctrl tap & hold beacon state machine (ignores Ctrl+C / Ctrl+V / Ctrl+Alt+L combos)
    private bool _wasCtrlDown;
    private bool _ctrlCombinedWithOtherKey;
    private bool _ctrlBeaconActive;
    private DateTime _ctrlDownUtc;

    private Polyline? _activeStroke;
    private Point _strokeStartPoint;
    private bool _isDrawingStroke;

    public event Action? RequestExitDrawToPing;
    public event Action? RequestCloseAll;

    public PresentationCanvasWindow()
    {
        InitializeComponent();

        _virtualScreen = WinForms.SystemInformation.VirtualScreen;

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        _trackingTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _trackingTimer.Tick += TrackingTimer_Tick;

        LostMouseCapture += (_, _) => FinishActiveStroke();
    }

    public void SetMode(PointerMode mode)
    {
        FinishActiveStroke();
        _mode = mode;
        HideBeacon();
        SeedInputStates();

        ApplyModeVisuals();
        UpdateClickThroughState();
        UpdatePointerVisualsNow();
    }

    public void SetAccentColor(Color color)
    {
        _accentColor = color;

        var strokeBrush = new SolidColorBrush(color);
        var softFill = new SolidColorBrush(Color.FromArgb(40, color.R, color.G, color.B));
        var lighterFill = new SolidColorBrush(Color.FromArgb(26, color.R, color.G, color.B));
        strokeBrush.Freeze();
        softFill.Freeze();
        lighterFill.Freeze();

        CursorHaloEllipse.Stroke = strokeBrush;
        CursorHaloEllipse.Fill = softFill;
        HaloGlowEffect.Color = color;

        BeaconOuterRing.Stroke = strokeBrush;
        BeaconOuterRing.Fill = lighterFill;
        BeaconInnerRing.Stroke = strokeBrush;
        BeaconInnerRing.Fill = softFill;
        BeaconGlowEffect.Color = color;
    }

    public void SetFadeLaser(bool fade)
    {
        _fadeLaserStrokes = fade;
    }

    public void ClearLaserStrokes()
    {
        FinishActiveStroke();
        LaserLayer.Children.Clear();
    }

    public void TriggerManualPing()
    {
        if (TryGetCursorDip(out Point pt))
        {
            SpawnSonarPingBurst(pt);
        }
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd != IntPtr.Zero)
        {
            SetWindowPos(
                _hwnd,
                new IntPtr(-1), // HWND_TOPMOST
                _virtualScreen.X,
                _virtualScreen.Y,
                _virtualScreen.Width,
                _virtualScreen.Height,
                0x0050); // SWP_NOACTIVATE | SWP_SHOWWINDOW
        }

        PresentationSource? source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            _dpiScaleX = source.CompositionTarget.TransformToDevice.M11;
            _dpiScaleY = source.CompositionTarget.TransformToDevice.M22;
        }

        SetAccentColor(_accentColor);
        ApplyModeVisuals();
        UpdateClickThroughState();
        SeedInputStates();
        UpdatePointerVisualsNow();
        _trackingTimer.Start();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _dpiScaleX = newDpi.DpiScaleX;
        _dpiScaleY = newDpi.DpiScaleY;

        if (_hwnd != IntPtr.Zero)
        {
            SetWindowPos(
                _hwnd,
                new IntPtr(-1),
                _virtualScreen.X,
                _virtualScreen.Y,
                _virtualScreen.Width,
                _virtualScreen.Height,
                0x0050);
        }
    }

    private void SeedInputStates()
    {
        // Avoid spurious sonar ping / click ripple from keys/buttons already held during hotkey launch or mode switch.
        _wasCtrlDown = (GetAsyncKeyState(VkControl) & 0x8000) != 0;
        _ctrlCombinedWithOtherKey = _wasCtrlDown;
        _ctrlBeaconActive = false;
        _wasLeftDown = (GetAsyncKeyState(VkLButton) & 0x8000) != 0;
        _wasRightDown = (GetAsyncKeyState(VkRButton) & 0x8000) != 0;
    }

    private void ApplyModeVisuals()
    {
        CursorHaloEllipse.Visibility = _mode == PointerMode.HaloRipple
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (_mode != PointerMode.KeyPing)
        {
            HideBeacon();
        }

        if (_mode == PointerMode.LaserDraw)
        {
            RootCanvas.Background = new SolidColorBrush(Color.FromArgb(2, 0, 0, 0));
            Cursor = Cursors.Cross;
        }
        else
        {
            RootCanvas.Background = Brushes.Transparent;
            Cursor = Cursors.Arrow;
        }
    }

    private void UpdateClickThroughState()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        int exStyle = GetWindowLong(_hwnd, GwlExStyle);
        exStyle |= WsExToolWindow;

        if (_mode == PointerMode.LaserDraw)
        {
            exStyle &= ~WsExTransparent;
            exStyle &= ~WsExNoActivate;
        }
        else
        {
            exStyle |= WsExTransparent | WsExNoActivate;
        }

        SetWindowLong(_hwnd, GwlExStyle, exStyle);

        if (_mode == PointerMode.LaserDraw)
        {
            Activate();
        }
    }

    private void TrackingTimer_Tick(object? sender, EventArgs e)
    {
        if (_mode == PointerMode.LaserDraw)
        {
            return;
        }

        if (_mode == PointerMode.KeyPing)
        {
            UpdateCtrlPingState();
            if (_ctrlBeaconActive)
            {
                UpdatePointerVisualsNow();
            }

            return;
        }

        UpdatePointerVisualsNow();

        // Click ripples active in HaloRipple mode.
        if (_mode == PointerMode.HaloRipple)
        {
            bool leftDown = (GetAsyncKeyState(VkLButton) & 0x8000) != 0;
            bool rightDown = (GetAsyncKeyState(VkRButton) & 0x8000) != 0;

            if (leftDown && !_wasLeftDown && TryGetCursorDip(out Point leftPt))
            {
                SpawnClickRipple(leftPt, _accentColor, isSecondary: false);
            }

            if (rightDown && !_wasRightDown && TryGetCursorDip(out Point rightPt))
            {
                SpawnClickRipple(rightPt, Color.FromRgb(244, 114, 182), isSecondary: true);
            }

            _wasLeftDown = leftDown;
            _wasRightDown = rightDown;
        }
    }

    private void UpdateCtrlPingState()
    {
        bool ctrlDown = (GetAsyncKeyState(VkControl) & 0x8000) != 0;
        // Only scan the 250 virtual keys when Ctrl is actually held down (cuts ~15,000 P/Invokes/sec to 60/sec when idle!).
        bool otherKeyDown = ctrlDown && IsAnyNonControlKeyPressed();

        if (ctrlDown && !_wasCtrlDown)
        {
            _ctrlDownUtc = DateTime.UtcNow;
            _ctrlCombinedWithOtherKey = otherKeyDown;
            _ctrlBeaconActive = false;
        }
        else if (ctrlDown && _wasCtrlDown)
        {
            if (otherKeyDown)
            {
                _ctrlCombinedWithOtherKey = true;
                if (_ctrlBeaconActive)
                {
                    HideBeacon();
                }
            }
            else if (!_ctrlCombinedWithOtherKey &&
                     !_ctrlBeaconActive &&
                     (DateTime.UtcNow - _ctrlDownUtc).TotalMilliseconds >= 210)
            {
                ShowBeacon();
                if (TryGetCursorDip(out Point pt))
                {
                    SpawnSonarRing(pt, _accentColor, startSize: 22, endSize: 135, durationMs: 560, delayMs: 0, strokeThickness: 3.5);
                }
            }
        }
        else if (!ctrlDown && _wasCtrlDown)
        {
            if (_ctrlBeaconActive)
            {
                HideBeacon();
            }
            else if (!_ctrlCombinedWithOtherKey && TryGetCursorDip(out Point pt))
            {
                // Clean solo Ctrl tap -> 3-ring radar sonar burst!
                SpawnSonarPingBurst(pt);
            }
        }

        _wasCtrlDown = ctrlDown;
    }

    private void ShowBeacon()
    {
        _ctrlBeaconActive = true;
        BeaconOverlay.Visibility = Visibility.Visible;

        var pulse = new DoubleAnimation(0.92, 1.12, TimeSpan.FromMilliseconds(460))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        BeaconPulseTransform.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
        BeaconPulseTransform.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
    }

    private void HideBeacon()
    {
        _ctrlBeaconActive = false;
        BeaconPulseTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        BeaconPulseTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        BeaconOverlay.Visibility = Visibility.Collapsed;
    }

    private void UpdatePointerVisualsNow()
    {
        if (!TryGetCursorDip(out Point pt))
        {
            return;
        }

        if (_mode == PointerMode.KeyPing && _ctrlBeaconActive)
        {
            Canvas.SetLeft(BeaconOverlay, pt.X - (BeaconOverlay.Width / 2.0));
            Canvas.SetTop(BeaconOverlay, pt.Y - (BeaconOverlay.Height / 2.0));
        }
        else if (_mode == PointerMode.HaloRipple)
        {
            Canvas.SetLeft(CursorHaloEllipse, pt.X - (CursorHaloEllipse.Width / 2.0));
            Canvas.SetTop(CursorHaloEllipse, pt.Y - (CursorHaloEllipse.Height / 2.0));
        }
    }

    private void SpawnSonarPingBurst(Point center)
    {
        // Three staggered expanding glowing radar rings + crisp center flash
        SpawnSonarRing(center, _accentColor, startSize: 16, endSize: 150, durationMs: 650, delayMs: 0, strokeThickness: 4.0);
        SpawnSonarRing(center, _accentColor, startSize: 16, endSize: 120, durationMs: 620, delayMs: 110, strokeThickness: 3.0);
        SpawnSonarRing(center, Colors.White, startSize: 12, endSize: 85, durationMs: 520, delayMs: 210, strokeThickness: 2.5);
    }

    private void SpawnSonarRing(
        Point center,
        Color color,
        double startSize,
        double endSize,
        int durationMs,
        int delayMs,
        double strokeThickness)
    {
        var ring = new Ellipse
        {
            Width = startSize,
            Height = startSize,
            Stroke = new SolidColorBrush(color),
            StrokeThickness = strokeThickness,
            Fill = new SolidColorBrush(Color.FromArgb(30, color.R, color.G, color.B)),
            Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(1, 1),
            IsHitTestVisible = false,
            Effect = new DropShadowEffect
            {
                Color = color,
                BlurRadius = 14,
                ShadowDepth = 0,
                Opacity = 0.85
            }
        };

        Canvas.SetLeft(ring, center.X - (startSize / 2.0));
        Canvas.SetTop(ring, center.Y - (startSize / 2.0));
        RippleLayer.Children.Add(ring);

        var begin = TimeSpan.FromMilliseconds(delayMs);
        var duration = TimeSpan.FromMilliseconds(durationMs);
        double scaleTarget = endSize / startSize;

        var scaleAnim = new DoubleAnimation(1.0, scaleTarget, duration)
        {
            BeginTime = begin,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        var fadeAnim = new DoubleAnimation(0.98, 0.0, duration)
        {
            BeginTime = begin,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };

        fadeAnim.Completed += (_, _) => RippleLayer.Children.Remove(ring);

        var transform = (ScaleTransform)ring.RenderTransform;
        transform.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        transform.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
        ring.BeginAnimation(OpacityProperty, fadeAnim);
    }

    private void SpawnClickRipple(Point center, Color color, bool isSecondary)
    {
        SpawnSonarRing(
            center,
            color,
            startSize: 14,
            endSize: isSecondary ? 64 : 76,
            durationMs: 430,
            delayMs: 0,
            strokeThickness: isSecondary ? 3.5 : 3.0);
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_mode != PointerMode.LaserDraw)
        {
            return;
        }

        Point pt = e.GetPosition(LaserLayer);
        _strokeStartPoint = pt;
        _isDrawingStroke = true;

        var stroke = new Polyline
        {
            Stroke = new SolidColorBrush(_accentColor),
            StrokeThickness = 4.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false,
            Effect = new DropShadowEffect
            {
                Color = _accentColor,
                BlurRadius = 14,
                ShadowDepth = 0,
                Opacity = 0.9
            }
        };
        stroke.Points.Add(pt);
        stroke.Points.Add(new Point(pt.X + 0.5, pt.Y + 0.5));

        LaserLayer.Children.Add(stroke);
        _activeStroke = stroke;
        CaptureMouse();
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        if (_mode != PointerMode.LaserDraw || !_isDrawingStroke || _activeStroke is null)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            FinishActiveStroke();
            return;
        }

        Point pt = e.GetPosition(LaserLayer);
        ModifierKeys mods = Keyboard.Modifiers;

        // Shift = crisp straight laser line, Ctrl = crisp glowing laser highlight box!
        if (mods.HasFlag(ModifierKeys.Control))
        {
            double x1 = Math.Min(_strokeStartPoint.X, pt.X);
            double y1 = Math.Min(_strokeStartPoint.Y, pt.Y);
            double x2 = Math.Max(_strokeStartPoint.X, pt.X);
            double y2 = Math.Max(_strokeStartPoint.Y, pt.Y);

            _activeStroke.Points.Clear();
            _activeStroke.Points.Add(new Point(x1, y1));
            _activeStroke.Points.Add(new Point(x2, y1));
            _activeStroke.Points.Add(new Point(x2, y2));
            _activeStroke.Points.Add(new Point(x1, y2));
            _activeStroke.Points.Add(new Point(x1, y1));
            return;
        }

        if (mods.HasFlag(ModifierKeys.Shift))
        {
            _activeStroke.Points.Clear();
            _activeStroke.Points.Add(_strokeStartPoint);
            _activeStroke.Points.Add(pt);
            return;
        }

        Point last = _activeStroke.Points[^1];
        if (Math.Abs(pt.X - last.X) >= 1.5 || Math.Abs(pt.Y - last.Y) >= 1.5)
        {
            _activeStroke.Points.Add(pt);
        }
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        FinishActiveStroke();
    }

    private void FinishActiveStroke()
    {
        if (!_isDrawingStroke && _activeStroke is null)
        {
            return;
        }

        _isDrawingStroke = false;
        ReleaseMouseCapture();

        Polyline? finishedStroke = _activeStroke;
        _activeStroke = null;

        if (finishedStroke is not null && _fadeLaserStrokes && LaserLayer.Children.Contains(finishedStroke))
        {
            ScheduleLaserFade(finishedStroke);
        }
    }

    private void ScheduleLaserFade(Polyline stroke)
    {
        var fade = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(950))
        {
            BeginTime = TimeSpan.FromMilliseconds(1250),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
        };

        fade.Completed += (_, _) => LaserLayer.Children.Remove(stroke);
        stroke.BeginAnimation(OpacityProperty, fade);
    }

    private void Window_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_mode == PointerMode.LaserDraw)
        {
            if (LaserLayer.Children.Count > 0)
            {
                ClearLaserStrokes();
            }
            else
            {
                RequestExitDrawToPing?.Invoke();
            }
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (_mode == PointerMode.LaserDraw)
            {
                RequestExitDrawToPing?.Invoke();
            }
            else
            {
                RequestCloseAll?.Invoke();
            }
        }
        else if (e.Key == Key.C && _mode == PointerMode.LaserDraw)
        {
            ClearLaserStrokes();
            e.Handled = true;
        }
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _trackingTimer.Stop();
        FinishActiveStroke();
        HideBeacon();
    }

    private bool TryGetCursorDip(out Point dipPoint)
    {
        if (!GetCursorPos(out NativePoint phys))
        {
            dipPoint = default;
            return false;
        }

        dipPoint = new Point(
            (phys.X - _virtualScreen.X) / _dpiScaleX,
            (phys.Y - _virtualScreen.Y) / _dpiScaleY);
        return true;
    }

    private static bool IsAnyNonControlKeyPressed()
    {
        // Include mouse buttons (0x01..0x06) so Ctrl+Click doesn't falsely trigger solo-Ctrl sonar pings.
        int[] mouseVks = [0x01, 0x02, 0x04, 0x05, 0x06];
        foreach (int vk in mouseVks)
        {
            if ((GetAsyncKeyState(vk) & 0x8000) != 0)
            {
                return true;
            }
        }

        // Check keyboard virtual keys (0x08..0xFE) excluding generic/left/right Ctrl.
        for (int vk = 0x08; vk <= 0xFE; vk++)
        {
            if (vk is VkControl or VkLControl or VkRControl)
            {
                continue;
            }

            if ((GetAsyncKeyState(vk) & 0x8000) != 0)
            {
                return true;
            }
        }

        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);
}
