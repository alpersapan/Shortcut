using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using Shortcut.Core;

namespace Shortcut.UI;

public partial class PopupHostWindow : Window, IToolHost
{
    private ITool? _activeTool;
    private bool _allowRealClose;
    private DateTime _lastHiddenUtc = DateTime.MinValue;

    public PopupHostWindow()
    {
        InitializeComponent();
        Icon = AppIconProvider.GetWpfIcon();
    }

    public bool WasJustHiddenRecently =>
        (DateTime.UtcNow - _lastHiddenUtc).TotalMilliseconds < 220;

    public void ShowTool(ITool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);

        if (_activeTool != tool)
        {
            _activeTool = tool;
            ToolTitleText.Text = tool.DisplayName;
            ToolSubtitleText.Text = tool.Subtitle;
            HotkeyBadgeText.Text = tool.DefaultHotkey.DisplayText;
            ToolContentHost.Content = tool.CreateView(this);
        }

        _activeTool.OnShown();

        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

        UpdateLayout();
        PositionBottomRight();
        PlayEntranceAnimation();

        Activate();
        BringToForeground();
    }

    public void ToggleTool(ITool tool)
    {
        if (IsVisible && _activeTool == tool)
        {
            HidePopup();
            return;
        }

        ShowTool(tool);
    }

    public void RequestClose() => HidePopup();

    public bool CopyText(string text) => ClipboardHelper.TrySetText(text);

    public bool CopyTextAndClose(string text)
    {
        bool copied = ClipboardHelper.TrySetText(text);
        HidePopup();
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
            HidePopup();
            return;
        }

        base.OnClosing(e);
    }

    private void HidePopup()
    {
        if (!IsVisible)
        {
            return;
        }

        _lastHiddenUtc = DateTime.UtcNow;
        Hide();
    }

    private void PositionBottomRight()
    {
        Rect workArea = SystemParameters.WorkArea;
        double width = ActualWidth > 0 ? ActualWidth : Width;
        double height = ActualHeight > 0 ? ActualHeight : Height;

        if (double.IsNaN(height) || height <= 0)
        {
            height = 240;
        }

        Left = workArea.Right - width;
        Top = workArea.Bottom - height;
    }

    private void PlayEntranceAnimation()
    {
        Opacity = 1;

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };

        var slide = new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        AnimatedContainer.BeginAnimation(OpacityProperty, fade);
        SlideTransform.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, slide);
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
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            HidePopup();
            return;
        }

        if (_activeTool is not null && _activeTool.HandleKeyDown(e))
        {
            e.Handled = true;
        }
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        HidePopup();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsVisible)
        {
            PositionBottomRight();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        HidePopup();
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}

