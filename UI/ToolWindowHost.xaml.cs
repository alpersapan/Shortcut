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

    public void RequestClose() => Hide();

    public bool CopyText(string text) => ClipboardHelper.TrySetText(text);

    public bool CopyTextAndClose(string text)
    {
        bool copied = ClipboardHelper.TrySetText(text);
        Hide();
        return copied;
    }

    public void CloseForShutdown()
    {
        _allowRealClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowRealClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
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
            RootFrameBorder.Padding = new Thickness(6);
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

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Hide();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}

