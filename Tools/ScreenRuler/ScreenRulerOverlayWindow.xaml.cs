using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Shortcut.Core;
using Drawing = System.Drawing;
using DrawingImaging = System.Drawing.Imaging;
using WinForms = System.Windows.Forms;

namespace Shortcut.Tools.ScreenRuler;

public partial class ScreenRulerOverlayWindow : Window
{
    private readonly IToolHost _host;
    private readonly Drawing.Rectangle _virtualScreen;
    private readonly byte[] _screenBgraPixels;

    private double _dpiScaleX = 1.0;
    private double _dpiScaleY = 1.0;

    private bool _isDragging;
    private bool _smartEdgeLocked;
    private int _dragStartPhysX;
    private int _dragStartPhysY;
    private RulerMeasurement? _currentMeasurement;

    public ScreenRulerOverlayWindow(IToolHost host)
    {
        _host = host;
        InitializeComponent();

        _virtualScreen = WinForms.SystemInformation.VirtualScreen;
        _screenBgraPixels = CaptureScreenPixelsBgra(_virtualScreen);

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        LostMouseCapture += (_, _) => _isDragging = false;
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            SetWindowPos(
                hwnd,
                new IntPtr(-1), // HWND_TOPMOST
                _virtualScreen.X,
                _virtualScreen.Y,
                _virtualScreen.Width,
                _virtualScreen.Height,
                0x0040); // SWP_SHOWWINDOW
        }

        PresentationSource? source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            _dpiScaleX = source.CompositionTarget.TransformToDevice.M11;
            _dpiScaleY = source.CompositionTarget.TransformToDevice.M22;
        }

        PositionTopToolbar();
        Activate();
    }

    private void PositionTopToolbar()
    {
        TopToolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double toolbarWidth = TopToolbar.DesiredSize.Width;

        // Center toolbar on the primary monitor's top area.
        Rect primaryWorkArea = SystemParameters.WorkArea;
        double offsetX = primaryWorkArea.Left - (_virtualScreen.X / _dpiScaleX);
        double offsetY = primaryWorkArea.Top - (_virtualScreen.Y / _dpiScaleY);

        Canvas.SetLeft(TopToolbar, offsetX + ((primaryWorkArea.Width - toolbarWidth) / 2.0));
        Canvas.SetTop(TopToolbar, offsetY + 14);
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        Point local = e.GetPosition(RulerCanvas);
        UpdateCrosshair(local);

        if (!GetCursorPos(out NativePoint phys))
        {
            return;
        }

        if (SmartEdgeModeRadio.IsChecked == true)
        {
            if (!_smartEdgeLocked)
            {
                UpdateSmartEdgeAt(phys.X, phys.Y);
            }

            return;
        }

        if (_isDragging)
        {
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                _isDragging = false;
                ReleaseMouseCapture();
                return;
            }

            (int endX, int endY) = ApplyShiftSnap(_dragStartPhysX, _dragStartPhysY, phys.X, phys.Y);
            _currentMeasurement = new RulerMeasurement(_dragStartPhysX, _dragStartPhysY, endX, endY);
            RenderBoxMeasurement(_currentMeasurement.Value);
        }
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsDescendantOf(e.OriginalSource as DependencyObject, TopToolbar))
        {
            return;
        }

        if (!GetCursorPos(out NativePoint phys))
        {
            return;
        }

        if (SmartEdgeModeRadio.IsChecked == true)
        {
            _smartEdgeLocked = !_smartEdgeLocked;
            if (!_smartEdgeLocked)
            {
                UpdateSmartEdgeAt(phys.X, phys.Y);
                ToolbarHintText.Text = "Sol Tık: Sabitle • C: Kopyala • Esc: Kapat";
            }
            else
            {
                DimensionSecondaryText.Text = "Sabitlendi (C: Kopyala)";
                ToolbarHintText.Text = "Sabitlendi — C: Kopyala • Sol Tık: Devam Et";
            }

            return;
        }

        _isDragging = true;
        _dragStartPhysX = phys.X;
        _dragStartPhysY = phys.Y;
        _currentMeasurement = new RulerMeasurement(phys.X, phys.Y, phys.X, phys.Y);
        CaptureMouse();
        RenderBoxMeasurement(_currentMeasurement.Value);
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        ReleaseMouseCapture();

        if (GetCursorPos(out NativePoint phys))
        {
            (int endX, int endY) = ApplyShiftSnap(_dragStartPhysX, _dragStartPhysY, phys.X, phys.Y);
            _currentMeasurement = new RulerMeasurement(_dragStartPhysX, _dragStartPhysY, endX, endY);
            RenderBoxMeasurement(_currentMeasurement.Value);
        }
    }

    private void Window_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        Close();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                Close();
                break;

            case Key.D1 or Key.NumPad1:
                BoxModeRadio.IsChecked = true;
                e.Handled = true;
                break;

            case Key.D2 or Key.NumPad2:
                SmartEdgeModeRadio.IsChecked = true;
                e.Handled = true;
                break;

            case Key.Tab:
                if (BoxModeRadio.IsChecked == true)
                {
                    SmartEdgeModeRadio.IsChecked = true;
                }
                else
                {
                    BoxModeRadio.IsChecked = true;
                }

                e.Handled = true;
                break;

            case Key.Enter:
                CopyCurrentMeasurement(asCss: false, closeAfter: true);
                e.Handled = true;
                break;

            case Key.C:
                bool asCss = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
                CopyCurrentMeasurement(asCss, closeAfter: false);
                e.Handled = true;
                break;
        }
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

    private void TopToolbar_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Prevent clicks on the floating toolbar from starting a drag measurement underneath.
        e.Handled = false;
    }

    private void ModeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || SelectionRect is null || SmartEdgeHLine is null || SmartEdgeModeRadio is null || ToolbarHintText is null)
        {
            return;
        }

        _isDragging = false;
        _smartEdgeLocked = false;
        _currentMeasurement = null;
        ReleaseMouseCapture();
        HideAllVisuals();

        if (SmartEdgeModeRadio.IsChecked == true)
        {
            ToolbarHintText.Text = "Sol Tık: Sabitle • C: Kopyala • Esc: Kapat";
            if (GetCursorPos(out NativePoint phys))
            {
                UpdateSmartEdgeAt(phys.X, phys.Y);
            }
        }
        else
        {
            ToolbarHintText.Text = "Shift: Düz çizgi • C: Kopyala • Esc: Kapat";
        }
    }

    private void CopyButton_Click(object sender, RoutedEventArgs e) =>
        CopyCurrentMeasurement(asCss: false, closeAfter: false);

    private void CopyCssButton_Click(object sender, RoutedEventArgs e) =>
        CopyCurrentMeasurement(asCss: true, closeAfter: false);

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void CopyCurrentMeasurement(bool asCss, bool closeAfter)
    {
        if (_currentMeasurement is null || (_currentMeasurement.Value.Width == 0 && _currentMeasurement.Value.Height == 0))
        {
            return;
        }

        string text = asCss
            ? _currentMeasurement.Value.FormatCss()
            : _currentMeasurement.Value.FormatCompact();

        if (_host.CopyText(text))
        {
            ToolbarHintText.Text = $"Kopyalandı: {text} ✓";
            if (closeAfter)
            {
                Close();
            }
        }
    }

    private void UpdateCrosshair(Point local)
    {
        double w = RulerCanvas.ActualWidth > 0 ? RulerCanvas.ActualWidth : ActualWidth;
        double h = RulerCanvas.ActualHeight > 0 ? RulerCanvas.ActualHeight : ActualHeight;

        CrosshairV.X1 = local.X;
        CrosshairV.X2 = local.X;
        CrosshairV.Y1 = 0;
        CrosshairV.Y2 = h;

        CrosshairH.X1 = 0;
        CrosshairH.X2 = w;
        CrosshairH.Y1 = local.Y;
        CrosshairH.Y2 = local.Y;
    }

    private void RenderBoxMeasurement(RulerMeasurement m)
    {
        HideSmartEdgeLines();

        double left = (m.Left - _virtualScreen.X) / _dpiScaleX;
        double top = (m.Top - _virtualScreen.Y) / _dpiScaleY;
        double width = Math.Max(1, m.Width / _dpiScaleX);
        double height = Math.Max(1, m.Height / _dpiScaleY);

        SelectionRect.Visibility = Visibility.Visible;
        Canvas.SetLeft(SelectionRect, left);
        Canvas.SetTop(SelectionRect, top);
        SelectionRect.Width = width;
        SelectionRect.Height = height;

        DimensionPrimaryText.Text = $"{m.Width} × {m.Height} px";
        string ratio = m.FormatAspectRatio();
        DimensionSecondaryText.Text = string.IsNullOrEmpty(ratio)
            ? $"Çapraz: {m.Diagonal:0.#} px"
            : $"Oran: {ratio}  •  Çapraz: {m.Diagonal:0.#} px";
        DimensionSecondaryText.Visibility = Visibility.Visible;

        PositionDimensionBadge(left + width + 10, top + height + 10, left, top, m.Right, m.Bottom);
    }

    private void UpdateSmartEdgeAt(int physX, int physY)
    {
        SelectionRect.Visibility = Visibility.Collapsed;

        int relX = physX - _virtualScreen.X;
        int relY = physY - _virtualScreen.Y;

        SmartEdgeBounds edges = ScreenRulerService.DetectSmartEdges(
            _screenBgraPixels,
            _virtualScreen.Width,
            _virtualScreen.Height,
            relX,
            relY);

        _currentMeasurement = new RulerMeasurement(
            _virtualScreen.X + edges.LeftX,
            _virtualScreen.Y + edges.TopY,
            _virtualScreen.X + edges.RightX,
            _virtualScreen.Y + edges.BottomY);

        double dipX = relX / _dpiScaleX;
        double dipY = relY / _dpiScaleY;
        double dipLeft = edges.LeftX / _dpiScaleX;
        double dipRight = edges.RightX / _dpiScaleX;
        double dipTop = edges.TopY / _dpiScaleY;
        double dipBottom = edges.BottomY / _dpiScaleY;

        // Horizontal span line + end caps
        SmartEdgeHLine.X1 = dipLeft;
        SmartEdgeHLine.X2 = dipRight;
        SmartEdgeHLine.Y1 = dipY;
        SmartEdgeHLine.Y2 = dipY;
        SmartEdgeHLine.Visibility = Visibility.Visible;

        SmartEdgeHCapLeft.X1 = dipLeft;
        SmartEdgeHCapLeft.X2 = dipLeft;
        SmartEdgeHCapLeft.Y1 = dipY - 6;
        SmartEdgeHCapLeft.Y2 = dipY + 6;
        SmartEdgeHCapLeft.Visibility = Visibility.Visible;

        SmartEdgeHCapRight.X1 = dipRight;
        SmartEdgeHCapRight.X2 = dipRight;
        SmartEdgeHCapRight.Y1 = dipY - 6;
        SmartEdgeHCapRight.Y2 = dipY + 6;
        SmartEdgeHCapRight.Visibility = Visibility.Visible;

        // Vertical span line + end caps
        SmartEdgeVLine.X1 = dipX;
        SmartEdgeVLine.X2 = dipX;
        SmartEdgeVLine.Y1 = dipTop;
        SmartEdgeVLine.Y2 = dipBottom;
        SmartEdgeVLine.Visibility = Visibility.Visible;

        SmartEdgeVCapTop.X1 = dipX - 6;
        SmartEdgeVCapTop.X2 = dipX + 6;
        SmartEdgeVCapTop.Y1 = dipTop;
        SmartEdgeVCapTop.Y2 = dipTop;
        SmartEdgeVCapTop.Visibility = Visibility.Visible;

        SmartEdgeVCapBottom.X1 = dipX - 6;
        SmartEdgeVCapBottom.X2 = dipX + 6;
        SmartEdgeVCapBottom.Y1 = dipBottom;
        SmartEdgeVCapBottom.Y2 = dipBottom;
        SmartEdgeVCapBottom.Visibility = Visibility.Visible;

        DimensionPrimaryText.Text = $"↔ {edges.Width} px   ↕ {edges.Height} px";
        DimensionSecondaryText.Text = _smartEdgeLocked ? "Sabitlendi (C: Kopyala)" : "Akıllı Kenar";
        DimensionSecondaryText.Visibility = Visibility.Visible;

        PositionDimensionBadge(dipX + 16, dipY + 16, dipX, dipY, physX, physY);
    }

    private void PositionDimensionBadge(double preferredX, double preferredY, double fallbackAnchorX, double fallbackAnchorY, int physAnchorX, int physAnchorY)
    {
        DimensionBadge.Visibility = Visibility.Visible;
        DimensionBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double bw = DimensionBadge.DesiredSize.Width;
        double bh = DimensionBadge.DesiredSize.Height;

        Drawing.Rectangle mon = WinForms.Screen.FromPoint(new Drawing.Point(physAnchorX, physAnchorY)).Bounds;
        double minX = (mon.Left - _virtualScreen.X) / _dpiScaleX;
        double minY = (mon.Top - _virtualScreen.Y) / _dpiScaleY;
        double maxX = (mon.Right - _virtualScreen.X) / _dpiScaleX;
        double maxY = (mon.Bottom - _virtualScreen.Y) / _dpiScaleY;

        double x = preferredX + bw + 8 > maxX ? fallbackAnchorX - bw - 10 : preferredX;
        double y = preferredY + bh + 8 > maxY ? fallbackAnchorY - bh - 10 : preferredY;

        Canvas.SetLeft(DimensionBadge, Math.Clamp(x, minX + 6, Math.Max(minX + 6, maxX - bw - 6)));
        Canvas.SetTop(DimensionBadge, Math.Clamp(y, minY + 6, Math.Max(minY + 6, maxY - bh - 6)));
    }

    private void HideAllVisuals()
    {
        SelectionRect.Visibility = Visibility.Collapsed;
        DimensionBadge.Visibility = Visibility.Collapsed;
        HideSmartEdgeLines();
    }

    private void HideSmartEdgeLines()
    {
        SmartEdgeHLine.Visibility = Visibility.Collapsed;
        SmartEdgeHCapLeft.Visibility = Visibility.Collapsed;
        SmartEdgeHCapRight.Visibility = Visibility.Collapsed;
        SmartEdgeVLine.Visibility = Visibility.Collapsed;
        SmartEdgeVCapTop.Visibility = Visibility.Collapsed;
        SmartEdgeVCapBottom.Visibility = Visibility.Collapsed;
    }

    private static (int EndX, int EndY) ApplyShiftSnap(int startX, int startY, int endX, int endY)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            return (endX, endY);
        }

        int dx = Math.Abs(endX - startX);
        int dy = Math.Abs(endY - startY);
        return dx >= dy ? (endX, startY) : (startX, endY);
    }

    private static byte[] CaptureScreenPixelsBgra(Drawing.Rectangle bounds)
    {
        int width = Math.Max(1, bounds.Width);
        int height = Math.Max(1, bounds.Height);

        using var bmp = new Drawing.Bitmap(width, height, DrawingImaging.PixelFormat.Format32bppArgb);
        using (Drawing.Graphics g = Drawing.Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size, Drawing.CopyPixelOperation.SourceCopy);
        }

        DrawingImaging.BitmapData data = bmp.LockBits(
            new Drawing.Rectangle(0, 0, width, height),
            DrawingImaging.ImageLockMode.ReadOnly,
            DrawingImaging.PixelFormat.Format32bppArgb);

        try
        {
            byte[] buffer = new byte[width * height * 4];
            int rowBytes = width * 4;
            for (int y = 0; y < height; y++)
            {
                IntPtr srcRow = IntPtr.Add(data.Scan0, y * data.Stride);
                Marshal.Copy(srcRow, buffer, y * rowBytes, rowBytes);
            }

            return buffer;
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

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
