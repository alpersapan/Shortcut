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
    private HwndSource? _hwndSource;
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
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            _hwndSource = source;
            _hwndSource.AddHook(WndProc);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        base.OnClosed(e);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmGetMinMaxInfo = 0x0024;
        if (msg == WmGetMinMaxInfo)
        {
            ApplyWorkAreaMaxBounds(hwnd, lParam);
            handled = true;
        }

        return IntPtr.Zero;
    }

    private static void ApplyWorkAreaMaxBounds(IntPtr hwnd, IntPtr lParam)
    {
        const uint MonitorDefaultToNearest = 0x00000002;
        IntPtr monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
        {
            return;
        }

        var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref monitorInfo))
        {
            return;
        }

        RECT work = monitorInfo.rcWork;
        RECT bounds = monitorInfo.rcMonitor;

        MINMAXINFO mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        mmi.ptMaxPosition.x = Math.Abs(work.Left - bounds.Left);
        mmi.ptMaxPosition.y = Math.Abs(work.Top - bounds.Top);
        mmi.ptMaxSize.x = Math.Abs(work.Right - work.Left);
        mmi.ptMaxSize.y = Math.Abs(work.Bottom - work.Top);
        Marshal.StructureToPtr(mmi, lParam, true);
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

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            RootFrameBorder.Padding = new Thickness(0);
            RootFrameBorder.BorderThickness = new Thickness(0);
            MaximizeButton.Content = "❐";
            MaximizeButton.ToolTip = "Önceki Boyut";
        }
        else
        {
            RootFrameBorder.Padding = new Thickness(0);
            RootFrameBorder.BorderThickness = new Thickness(1);
            MaximizeButton.Content = "□";
            MaximizeButton.ToolTip = "Ekranı Kapla";
        }
    }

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
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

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

