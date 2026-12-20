using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Shortcut.Core;

namespace Shortcut.Tools.LiveMagnifier;

public partial class MagnifierControlBarWindow : Window
{
    private readonly MagnifierLensWindow _lens;
    private readonly Action _onCloseSession;
    private readonly SolidColorBrush _swatchBrush = new(Color.FromRgb(56, 189, 248));

    public MagnifierControlBarWindow(MagnifierLensWindow lens, Action onCloseSession)
    {
        _lens = lens;
        _onCloseSession = onCloseSession;

        InitializeComponent();
        CenterColorSwatch.Background = _swatchBrush;

        _lens.FrozenChanged += isFrozen =>
            Dispatcher.BeginInvoke(() => FreezeToggle.IsChecked = isFrozen);
        _lens.ZoomChanged += zoom =>
            Dispatcher.BeginInvoke(() => ZoomValueText.Text = $"{zoom:0.#}x");
        _lens.CenterColorChanged += (color, hex) =>
            Dispatcher.BeginInvoke(() =>
            {
                _swatchBrush.Color = color;
                CenterHexText.Text = hex;
            });

        Loaded += (_, _) => PositionTopCenter();
    }

    private void PositionTopCenter()
    {
        Rect workArea = SystemParameters.WorkArea;
        Left = workArea.Left + ((workArea.Width - ActualWidth) / 2.0);
        Top = workArea.Top + 10;
    }

    private void UpdateZoom(double newZoom)
    {
        double applied = _lens.SetZoom(newZoom);
        ZoomValueText.Text = $"{applied:0.#}x";
    }

    private void DragHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void ZoomOut_Click(object sender, RoutedEventArgs e) =>
        UpdateZoom(_lens.Zoom - (_lens.Zoom > 4 ? 1.0 : 0.5));

    private void ZoomIn_Click(object sender, RoutedEventArgs e) =>
        UpdateZoom(_lens.Zoom + (_lens.Zoom >= 4 ? 1.0 : 0.5));

    private void ZoomPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && double.TryParse(btn.Tag?.ToString(), out double target))
        {
            UpdateZoom(target);
        }
    }

    private void ShapeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        _lens.SetShape(SquareRadio.IsChecked == true ? MagnifierShape.Square : MagnifierShape.Circle);
    }

    private void SizeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        if (sender is RadioButton rb && double.TryParse(rb.Tag?.ToString(), out double diameter))
        {
            _lens.SetLensSize(diameter);
        }
    }

    private void PixelModeToggle_Click(object sender, RoutedEventArgs e) =>
        _lens.SetPixelMode(PixelModeToggle.IsChecked == true);

    private void FreezeToggle_Click(object sender, RoutedEventArgs e) =>
        _lens.SetFrozen(FreezeToggle.IsChecked == true);

    private async void CopyHexButton_Click(object sender, RoutedEventArgs e)
    {
        string hex = _lens.CenterHex;
        if (ClipboardHelper.TrySetText(hex))
        {
            CenterHexText.Text = "Kopyalandı ✓";
            await Task.Delay(900);
            CenterHexText.Text = _lens.CenterHex;
        }
    }

    private async void CopyImageButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lens.TryCopyMagnifiedImage())
        {
            CopyImageButton.Content = "✓";
            await Task.Delay(900);
            CopyImageButton.Content = "📷";
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) =>
        _onCloseSession();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _onCloseSession();
        }
    }
}

