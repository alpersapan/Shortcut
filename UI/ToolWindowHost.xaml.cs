using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Shortcut.Core;

namespace Shortcut.UI;

public partial class ToolWindowHost : Window, IToolHost
{
    private readonly ITool _tool;
    private bool _allowRealClose;
    private bool _hasBeenPositioned;

    public event Action? Hidden;

    public ToolWindowHost(ITool tool)
    {
        _tool = tool;
        InitializeComponent();

        ToolWindowSize size = tool.WindowSize;
        Width = size.Width;
        Height = size.Height;
        MinWidth = size.MinWidth;
        MinHeight = size.MinHeight;

        var appIcon = AppIconProvider.GetWpfIcon();
        Icon = appIcon;
        TitleBarIcon.Source = appIcon;

        Title = $"Shortcut — {tool.DisplayName}";
        ToolTitleText.Text = tool.DisplayName;
        ToolSubtitleText.Text = tool.Subtitle;
        HotkeyBadgeText.Text = tool.DefaultHotkey.DisplayText;
        ToolContentHost.Content = tool.CreateView(this);
    }

    public void ShowAndFocus()
    {
        if (!IsVisible)
        {
            if (!_hasBeenPositioned)
            {
                CenterOnWorkArea();
                _hasBeenPositioned = true;
            }

            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        _tool.OnShown();
        Activate();
        BringToForeground();
    }

    public void RequestClose() => HideAndNotify();

    public bool CopyText(string text) => ClipboardHelper.TrySetText(text);

    public bool CopyTextAndClose(string text)
    {
        bool copied = ClipboardHelper.TrySetText(text);
        HideAndNotify();
        return copied;
    }

    public void CloseForShutdown()
    {
        _allowRealClose = true;
        Close();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            EnableImmersiveDarkMode(hwnd);
        }
    }

    private static void EnableImmersiveDarkMode(IntPtr hwnd)
    {
        const int DwmwaUseImmersiveDarkMode = 20;
        int dark = 1;
        _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowRealClose)
        {
            e.Cancel = true;
            HideAndNotify();
            return;
        }

        base.OnClosing(e);
    }

    private void HideAndNotify()
    {
        if (!IsVisible)
        {
            return;
        }

        Hide();
        _tool.OnHidden();
        Hidden?.Invoke();
    }

    private void CenterOnWorkArea()
    {
        Rect workArea = SystemParameters.WorkArea;

        double maxW = Math.Max(320, workArea.Width - 24);
        double maxH = Math.Max(240, workArea.Height - 24);

        if (Width > maxW)
        {
            Width = maxW;
            if (MinWidth > Width)
            {
                MinWidth = Width;
            }
        }

        if (Height > maxH)
        {
            Height = maxH;
            if (MinHeight > Height)
            {
                MinHeight = Height;
            }
        }

        Left = Math.Max(workArea.Left, workArea.Left + (workArea.Width - Width) / 2);
        Top = Math.Max(workArea.Top, workArea.Top + (workArea.Height - Height) / 2);
    }

    private void BringToForeground()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            SetForegroundWindow(hwnd);
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_tool.HandleKeyDown(e))
        {
            e.Handled = true;
        }
    }

    private void Window_StateChanged(object sender, EventArgs e) => UpdateWindowFrameForState();

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            UpdateWindowFrameForState();
        }
    }

    private void Window_LocationChanged(object sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            UpdateWindowFrameForState();
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (WindowState == WindowState.Maximized)
        {
            UpdateWindowFrameForState();
        }
    }

    private void UpdateWindowFrameForState()
    {
        if (WindowState == WindowState.Maximized)
        {
            Thickness pad = ComputeMaximizedOverhangPadding();
            if (!AreThicknessesEqual(RootFrameBorder.Padding, pad))
            {
                RootFrameBorder.Padding = pad;
            }

            RootFrameBorder.BorderThickness = new Thickness(0);
            MaximizeButton.Content = "❐";
            MaximizeButton.ToolTip = "Önceki Boyut";
        }
        else
        {
            var zero = new Thickness(0);
            if (!AreThicknessesEqual(RootFrameBorder.Padding, zero))
            {
                RootFrameBorder.Padding = zero;
            }

            RootFrameBorder.BorderThickness = new Thickness(1);
            MaximizeButton.Content = "□";
            MaximizeButton.ToolTip = "Ekranı Kapla";
        }
    }

    private Thickness ComputeMaximizedOverhangPadding()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out RECT winRect))
        {
            return SystemParameters.WindowResizeBorderThickness;
        }

        const uint MonitorDefaultToNearest = 0x00000002;
        IntPtr monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
        {
            return SystemParameters.WindowResizeBorderThickness;
        }

        var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref monitorInfo))
        {
            return SystemParameters.WindowResizeBorderThickness;
        }

        RECT work = monitorInfo.rcWork;
        double leftPx = Math.Max(0, work.Left - winRect.Left);
        double topPx = Math.Max(0, work.Top - winRect.Top);
        double rightPx = Math.Max(0, winRect.Right - work.Right);
        double bottomPx = Math.Max(0, winRect.Bottom - work.Bottom);

        double scaleX = 1.0;
        double scaleY = 1.0;
        PresentationSource? source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            scaleX = source.CompositionTarget.TransformToDevice.M11;
            scaleY = source.CompositionTarget.TransformToDevice.M22;
        }

        if (scaleX <= 0) scaleX = 1.0;
        if (scaleY <= 0) scaleY = 1.0;

        // Clamp to a sane range so transient minimize/restore transitions never distort layout.
        double leftDip = Math.Clamp(leftPx / scaleX, 0, 24);
        double topDip = Math.Clamp(topPx / scaleY, 0, 24);
        double rightDip = Math.Clamp(rightPx / scaleX, 0, 24);
        double bottomDip = Math.Clamp(bottomPx / scaleY, 0, 24);
        return new Thickness(leftDip, topDip, rightDip, bottomDip);
    }

    private static bool AreThicknessesEqual(Thickness a, Thickness b) =>
        Math.Abs(a.Left - b.Left) < 0.25 &&
        Math.Abs(a.Top - b.Top) < 0.25 &&
        Math.Abs(a.Right - b.Right) < 0.25 &&
        Math.Abs(a.Bottom - b.Bottom) < 0.25;

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void MaximizeButton_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void CloseButton_Click(object sender, RoutedEventArgs e) => HideAndNotify();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }
}

