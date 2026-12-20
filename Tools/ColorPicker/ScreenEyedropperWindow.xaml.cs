using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using DrawingImaging = System.Drawing.Imaging;
using WinForms = System.Windows.Forms;

namespace Shortcut.Tools.ColorPicker;

public partial class ScreenEyedropperWindow : Window
{
    private const int SampleRadius = 5;
    private const int SampleDiameter = (SampleRadius * 2) + 1; // 11x11 pixels

    private readonly Drawing.Rectangle _virtualScreen;
    private readonly byte[] _screenBgraPixels;
    private readonly int _screenWidth;
    private readonly int _screenHeight;
    private readonly WriteableBitmap _loupeBitmap;
    private readonly byte[] _loupeBuffer = new byte[SampleDiameter * SampleDiameter * 4];
    private readonly SolidColorBrush _swatchBrush = new(Colors.Transparent);

    public RgbColor? PickedColor { get; private set; }
    private RgbColor _hoveredColor = new(79, 140, 255);

    public ScreenEyedropperWindow()
    {
        InitializeComponent();

        _virtualScreen = WinForms.SystemInformation.VirtualScreen;
        _screenWidth = Math.Max(1, _virtualScreen.Width);
        _screenHeight = Math.Max(1, _virtualScreen.Height);
        // Copy pixels once via LockBits so MouseMove reads pure RAM with zero GDI+ GetPixel P/Invokes!
        _screenBgraPixels = CaptureVirtualScreenPixels(_virtualScreen);
        _loupeBitmap = new WriteableBitmap(
            SampleDiameter,
            SampleDiameter,
            96,
            96,
            PixelFormats.Bgra32,
            null);

        LoupeImage.Source = _loupeBitmap;
        LoupeColorSwatch.Background = _swatchBrush;

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        Loaded += (_, _) =>
        {
            Activate();
            UpdateAtCursor();
        };
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            // Cover the exact physical virtual desktop across all monitors.
            SetWindowPos(
                hwnd,
                new IntPtr(-1), // HWND_TOPMOST
                _virtualScreen.X,
                _virtualScreen.Y,
                _virtualScreen.Width,
                _virtualScreen.Height,
                0x0040); // SWP_SHOWWINDOW
        }
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        UpdateAtCursor();
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        UpdateAtCursor();
        PickedColor = _hoveredColor;
        DialogResult = true;
        Close();
    }

    private void Window_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        PickedColor = null;
        DialogResult = false;
        Close();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            PickedColor = null;
            DialogResult = false;
            Close();
        }
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        // Pixel buffer is managed RAM; GDI+ bitmap was already disposed right after capture.
    }

    private void UpdateAtCursor()
    {
        if (!GetCursorPos(out NativePoint pt))
        {
            return;
        }

        int centerX = pt.X - _virtualScreen.X;
        int centerY = pt.Y - _virtualScreen.Y;

        int maxX = _screenWidth - 1;
        int maxY = _screenHeight - 1;

        int clampedCenterX = Math.Clamp(centerX, 0, maxX);
        int clampedCenterY = Math.Clamp(centerY, 0, maxY);

        int centerIdx = ((clampedCenterY * _screenWidth) + clampedCenterX) * 4;
        _hoveredColor = new RgbColor(
            _screenBgraPixels[centerIdx + 2],
            _screenBgraPixels[centerIdx + 1],
            _screenBgraPixels[centerIdx]);

        // Fill 11x11 BGRA buffer directly from RAM for zero-P/Invoke nearest-neighbor magnifier.
        int offset = 0;
        for (int dy = -SampleRadius; dy <= SampleRadius; dy++)
        {
            int sy = Math.Clamp(centerY + dy, 0, maxY);
            int rowBase = sy * _screenWidth;
            for (int dx = -SampleRadius; dx <= SampleRadius; dx++)
            {
                int sx = Math.Clamp(centerX + dx, 0, maxX);
                int srcIdx = (rowBase + sx) * 4;
                _loupeBuffer[offset++] = _screenBgraPixels[srcIdx];
                _loupeBuffer[offset++] = _screenBgraPixels[srcIdx + 1];
                _loupeBuffer[offset++] = _screenBgraPixels[srcIdx + 2];
                _loupeBuffer[offset++] = 255;
            }
        }

        _loupeBitmap.WritePixels(
            new Int32Rect(0, 0, SampleDiameter, SampleDiameter),
            _loupeBuffer,
            SampleDiameter * 4,
            0);

        _swatchBrush.Color = _hoveredColor.ToWpfColor();
        LoupeHexText.Text = ColorPickerService.ToHex(_hoveredColor);
        LoupeRgbText.Text = $"{_hoveredColor.R}, {_hoveredColor.G}, {_hoveredColor.B}";

        PositionLoupeNearCursor(pt);
    }

    private void PositionLoupeNearCursor(NativePoint physCursor)
    {
        Point localMouse = OverlayCanvas.PointFromScreen(new Point(physCursor.X, physCursor.Y));
        double cardWidth = LoupeCard.ActualWidth > 0 ? LoupeCard.ActualWidth : 154;
        double cardHeight = LoupeCard.ActualHeight > 0 ? LoupeCard.ActualHeight : 206;

        Drawing.Rectangle monitorBounds = WinForms.Screen.FromPoint(new Drawing.Point(physCursor.X, physCursor.Y)).Bounds;
        Point monTopLeft = OverlayCanvas.PointFromScreen(new Point(monitorBounds.Left, monitorBounds.Top));
        Point monBottomRight = OverlayCanvas.PointFromScreen(new Point(monitorBounds.Right, monitorBounds.Bottom));

        const double gap = 22;
        double left = localMouse.X + gap;
        double top = localMouse.Y + gap;

        if (left + cardWidth + 8 > monBottomRight.X)
        {
            left = localMouse.X - cardWidth - gap;
        }

        if (top + cardHeight + 8 > monBottomRight.Y)
        {
            top = localMouse.Y - cardHeight - gap;
        }

        Canvas.SetLeft(LoupeCard, Math.Clamp(left, monTopLeft.X + 4, Math.Max(monTopLeft.X + 4, monBottomRight.X - cardWidth - 4)));
        Canvas.SetTop(LoupeCard, Math.Clamp(top, monTopLeft.Y + 4, Math.Max(monTopLeft.Y + 4, monBottomRight.Y - cardHeight - 4)));
    }

    private static byte[] CaptureVirtualScreenPixels(Drawing.Rectangle bounds)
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

