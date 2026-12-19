using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Drawing = System.Drawing;
using DrawingImaging = System.Drawing.Imaging;
using WinForms = System.Windows.Forms;

namespace Shortcut.Tools.ScreenCapture;

public partial class RegionCaptureOverlayWindow : Window
{
    private readonly Drawing.Rectangle _virtualScreen;
    private readonly Drawing.Bitmap _screenSnapshot;

    private double _dpiScaleX = 1.0;
    private double _dpiScaleY = 1.0;

    private bool _isDragging;
    private int _startPhysX;
    private int _startPhysY;

    public Drawing.Bitmap? CapturedBitmap { get; private set; }

    public RegionCaptureOverlayWindow()
    {
        InitializeComponent();

        _virtualScreen = WinForms.SystemInformation.VirtualScreen;
        _screenSnapshot = ScreenCaptureService.CaptureFullVirtualScreen();

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        LostMouseCapture += (_, _) =>
        {
            if (_isDragging)
            {
                _isDragging = false;
                SelectionBorder.Visibility = Visibility.Collapsed;
                SizeBadge.Visibility = Visibility.Collapsed;
                UpdateDimGeometry(null);
            }
        };
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            SetWindowPos(
                hwnd,
                new IntPtr(-1),
                _virtualScreen.X,
                _virtualScreen.Y,
                _virtualScreen.Width,
                _virtualScreen.Height,
                0x0040);
        }

        PresentationSource? source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            _dpiScaleX = source.CompositionTarget.TransformToDevice.M11;
            _dpiScaleY = source.CompositionTarget.TransformToDevice.M22;
        }

        UpdateDimGeometry(null);
        PositionHintPill();
        Activate();
    }

    private void PositionHintPill()
    {
        HintPill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double pillWidth = HintPill.DesiredSize.Width;

        Rect primaryWorkArea = SystemParameters.WorkArea;
        double offsetX = primaryWorkArea.Left - (_virtualScreen.X / _dpiScaleX);
        double offsetY = primaryWorkArea.Top - (_virtualScreen.Y / _dpiScaleY);

        Canvas.SetLeft(HintPill, offsetX + ((primaryWorkArea.Width - pillWidth) / 2.0));
        Canvas.SetTop(HintPill, offsetY + 16);
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!GetCursorPos(out NativePoint phys))
        {
            return;
        }

        _isDragging = true;
        _startPhysX = phys.X;
        _startPhysY = phys.Y;
        CaptureMouse();
        UpdateSelectionVisual(phys.X, phys.Y);
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _isDragging = false;
            ReleaseMouseCapture();
            SelectionBorder.Visibility = Visibility.Collapsed;
            SizeBadge.Visibility = Visibility.Collapsed;
            UpdateDimGeometry(null);
            return;
        }

        if (!GetCursorPos(out NativePoint phys))
        {
            return;
        }

        UpdateSelectionVisual(phys.X, phys.Y);
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        ReleaseMouseCapture();

        if (!GetCursorPos(out NativePoint phys))
        {
            DialogResult = false;
            Close();
            return;
        }

        int x1 = Math.Clamp(Math.Min(_startPhysX, phys.X) - _virtualScreen.X, 0, _screenSnapshot.Width - 1);
        int y1 = Math.Clamp(Math.Min(_startPhysY, phys.Y) - _virtualScreen.Y, 0, _screenSnapshot.Height - 1);
        int x2 = Math.Clamp(Math.Max(_startPhysX, phys.X) - _virtualScreen.X, 0, _screenSnapshot.Width);
        int y2 = Math.Clamp(Math.Max(_startPhysY, phys.Y) - _virtualScreen.Y, 0, _screenSnapshot.Height);

        int cropW = x2 - x1;
        int cropH = y2 - y1;

        if (cropW < 4 || cropH < 4)
        {
            SelectionBorder.Visibility = Visibility.Collapsed;
            SizeBadge.Visibility = Visibility.Collapsed;
            UpdateDimGeometry(null);
            return;
        }

        var cropped = new Drawing.Bitmap(cropW, cropH, DrawingImaging.PixelFormat.Format32bppArgb);
        using (Drawing.Graphics g = Drawing.Graphics.FromImage(cropped))
        {
            g.DrawImage(
                _screenSnapshot,
                new Drawing.Rectangle(0, 0, cropW, cropH),
                new Drawing.Rectangle(x1, y1, cropW, cropH),
                Drawing.GraphicsUnit.Pixel);
        }

        CapturedBitmap = cropped;
        DialogResult = true;
        Close();
    }

    private void Window_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        CapturedBitmap = null;
        DialogResult = false;
        Close();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CapturedBitmap = null;
            DialogResult = false;
            Close();
        }
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _screenSnapshot.Dispose();
    }

    private void UpdateSelectionVisual(int currentPhysX, int currentPhysY)
    {
        int physLeft = Math.Min(_startPhysX, currentPhysX);
        int physTop = Math.Min(_startPhysY, currentPhysY);
        int physW = Math.Abs(currentPhysX - _startPhysX);
        int physH = Math.Abs(currentPhysY - _startPhysY);

        double left = (physLeft - _virtualScreen.X) / _dpiScaleX;
        double top = (physTop - _virtualScreen.Y) / _dpiScaleY;
        double w = Math.Max(1, physW / _dpiScaleX);
        double h = Math.Max(1, physH / _dpiScaleY);

        SelectionBorder.Visibility = Visibility.Visible;
        Canvas.SetLeft(SelectionBorder, left);
        Canvas.SetTop(SelectionBorder, top);
        SelectionBorder.Width = w;
        SelectionBorder.Height = h;

        UpdateDimGeometry(new Rect(left, top, w, h));

        SizeBadgeText.Text = $"{physW} × {physH} px";
        SizeBadge.Visibility = Visibility.Visible;
        SizeBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        Drawing.Rectangle mon = WinForms.Screen.FromPoint(new Drawing.Point(currentPhysX, currentPhysY)).Bounds;
        double minX = (mon.Left - _virtualScreen.X) / _dpiScaleX;
        double minY = (mon.Top - _virtualScreen.Y) / _dpiScaleY;
        double maxX = (mon.Right - _virtualScreen.X) / _dpiScaleX;
        double maxY = (mon.Bottom - _virtualScreen.Y) / _dpiScaleY;
        double bw = SizeBadge.DesiredSize.Width;
        double bh = SizeBadge.DesiredSize.Height;

        double badgeY = top - bh - 8;
        if (badgeY < minY + 8)
        {
            badgeY = top + h + 8;
        }

        if (badgeY + bh > maxY - 8)
        {
            badgeY = Math.Max(minY + 8, top + 8);
        }

        Canvas.SetLeft(SizeBadge, Math.Clamp(left, minX + 8, Math.Max(minX + 8, maxX - bw - 8)));
        Canvas.SetTop(SizeBadge, Math.Clamp(badgeY, minY + 8, Math.Max(minY + 8, maxY - bh - 8)));
    }

    private void UpdateDimGeometry(Rect? cutout)
    {
        double fullW = _virtualScreen.Width / _dpiScaleX;
        double fullH = _virtualScreen.Height / _dpiScaleY;
        var fullRect = new RectangleGeometry(new Rect(0, 0, fullW, fullH));

        if (cutout.HasValue && cutout.Value.Width > 1 && cutout.Value.Height > 1)
        {
            DimOverlayPath.Data = new CombinedGeometry(
                GeometryCombineMode.Exclude,
                fullRect,
                new RectangleGeometry(cutout.Value));
        }
        else
        {
            DimOverlayPath.Data = fullRect;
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

