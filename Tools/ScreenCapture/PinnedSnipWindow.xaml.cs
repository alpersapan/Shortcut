using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shortcut.UI;

namespace Shortcut.Tools.ScreenCapture;

public partial class PinnedSnipWindow : Window
{
    private static readonly List<PinnedSnipWindow> ActivePins = [];
    private static readonly SolidColorBrush IdleBorderBrush = CreateFrozenBrush(70, 78, 102);
    private static readonly SolidColorBrush HoverBorderBrush = CreateFrozenBrush(167, 139, 250);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private readonly BitmapSource _image;
    private readonly double _baseWidth;
    private readonly double _baseHeight;
    private double _zoom = 1.0;
    private bool _isSemiTransparent;

    public PinnedSnipWindow(BitmapSource image)
    {
        _image = image;
        InitializeComponent();

        Icon = AppIconProvider.GetWpfIcon();
        PinnedImage.Source = _image;

        // Convert physical pixels to DIPs using current DPI scale so pinned snips match captured size on high-DPI displays.
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double dipImageW = _image.PixelWidth / Math.Max(0.5, dpi.DpiScaleX);
        double dipImageH = _image.PixelHeight / Math.Max(0.5, dpi.DpiScaleY);

        Rect workArea = SystemParameters.WorkArea;
        double maxInitialW = workArea.Width * 0.65;
        double maxInitialH = workArea.Height * 0.65;
        double fitScale = Math.Min(1.0, Math.Min(maxInitialW / Math.Max(1, dipImageW), maxInitialH / Math.Max(1, dipImageH)));

        _baseWidth = Math.Max(80, dipImageW * fitScale);
        _baseHeight = Math.Max(60, dipImageH * fitScale);

        ApplyZoom();

        // Stagger slightly if multiple pins are open.
        int offset = (ActivePins.Count % 5) * 26;
        Left = workArea.Right - _baseWidth - 48 - offset;
        Top = workArea.Top + 32 + offset;

        ActivePins.Add(this);
    }

    public static void CloseAll()
    {
        foreach (PinnedSnipWindow pin in ActivePins.ToArray())
        {
            pin.Close();
        }

        ActivePins.Clear();
    }

    private void ApplyZoom()
    {
        PinnedImage.Width = Math.Round(_baseWidth * _zoom);
        PinnedImage.Height = Math.Round(_baseHeight * _zoom);
        ZoomBadgeText.Text = $"{Math.Round(_zoom * 100):0}% • Tekerlek: Yakınlaştır";
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        FrameBorder.BorderBrush = HoverBorderBrush;
        HoverToolbar.Visibility = Visibility.Visible;
        ZoomBadge.Visibility = Visibility.Visible;
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        FrameBorder.BorderBrush = IdleBorderBrush;
        HoverToolbar.Visibility = Visibility.Collapsed;
        ZoomBadge.Visibility = Visibility.Collapsed;
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1 &&
            e.ButtonState == MouseButtonState.Pressed &&
            !IsDescendantOf(e.OriginalSource as DependencyObject, HoverToolbar))
        {
            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
                // Ignore if window is closing or button released.
            }
        }
    }

    private void Window_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IsDescendantOf(e.OriginalSource as DependencyObject, HoverToolbar))
        {
            return;
        }

        e.Handled = true;
        Close();
    }

    private static bool IsDescendantOf(DependencyObject? source, DependencyObject ancestor)
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        double step = e.Delta > 0 ? 0.12 : -0.12;
        _zoom = Math.Clamp(_zoom + step, 0.3, 3.0);
        ApplyZoom();
        e.Handled = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C)
        {
            e.Handled = true;
            try
            {
                Clipboard.SetImage(_image);
            }
            catch
            {
                // Ignore clipboard lock error.
            }
        }
    }

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetImage(_image);
        }
        catch
        {
            // Ignore clipboard lock error
        }
    }

    private void OpacityButton_Click(object sender, RoutedEventArgs e)
    {
        _isSemiTransparent = !_isSemiTransparent;
        Opacity = _isSemiTransparent ? 0.65 : 1.0;
        OpacityButton.Content = _isSemiTransparent ? "%65" : "%100";
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closed(object? sender, EventArgs e)
    {
        ActivePins.Remove(this);
    }
}

