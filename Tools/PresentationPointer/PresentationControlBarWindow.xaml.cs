using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Shortcut.Tools.PresentationPointer;

public partial class PresentationControlBarWindow : Window
{
    private readonly PresentationCanvasWindow _canvas;
    private readonly Action _onCloseSession;

    public PresentationControlBarWindow(PresentationCanvasWindow canvas, Action onCloseSession)
    {
        _canvas = canvas;
        _onCloseSession = onCloseSession;

        InitializeComponent();

        Loaded += (_, _) => PositionTopCenter();
    }

    public void SelectModeFromCode(PointerMode mode)
    {
        switch (mode)
        {
            case PointerMode.KeyPing:
                KeyPingRadio.IsChecked = true;
                break;
            case PointerMode.HaloRipple:
                HaloRadio.IsChecked = true;
                break;
            case PointerMode.LaserDraw:
                LaserRadio.IsChecked = true;
                break;
        }
    }

    private void PositionTopCenter()
    {
        Rect workArea = SystemParameters.WorkArea;
        Left = workArea.Left + ((workArea.Width - ActualWidth) / 2.0);
        Top = workArea.Top + 10;
    }

    private void DragHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void ModeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || KeyPingHintPanel is null || LaserOptionsPanel is null)
        {
            return;
        }

        PointerMode mode = PointerMode.KeyPing;
        if (HaloRadio.IsChecked == true) mode = PointerMode.HaloRipple;
        else if (LaserRadio.IsChecked == true) mode = PointerMode.LaserDraw;

        KeyPingHintPanel.Visibility = mode == PointerMode.KeyPing ? Visibility.Visible : Visibility.Collapsed;
        LaserOptionsPanel.Visibility = mode == PointerMode.LaserDraw ? Visibility.Visible : Visibility.Collapsed;

        _canvas.SetMode(mode);

        // Keep the control bar above the overlay window even when LaserDraw activates the canvas.
        Topmost = false;
        Topmost = true;
    }

    private void ColorRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        Color color = Color.FromRgb(250, 204, 21);
        if (RedColorRadio.IsChecked == true) color = Color.FromRgb(239, 68, 68);
        else if (BlueColorRadio.IsChecked == true) color = Color.FromRgb(56, 189, 248);
        else if (GreenColorRadio.IsChecked == true) color = Color.FromRgb(74, 222, 128);

        _canvas.SetAccentColor(color);
    }

    private void FadeLaserToggle_Click(object sender, RoutedEventArgs e)
    {
        bool fade = FadeLaserToggle.IsChecked == true;
        FadeLaserToggle.Content = fade ? "Sönen İz" : "Sabit Kalem";
        _canvas.SetFadeLaser(fade);
    }

    private void ClearLaser_Click(object sender, RoutedEventArgs e) =>
        _canvas.ClearLaserStrokes();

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
