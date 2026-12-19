using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing = System.Drawing;
using DrawingImaging = System.Drawing.Imaging;

namespace Shortcut.Tools.LiveMagnifier;

public enum MagnifierShape
{
    Circle,
    Square
}

public partial class MagnifierLensWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const uint WdaExcludeFromCapture = 0x00000011;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const int Srccopy = 0x00CC0020;
    private const int VkMButton = 0x04;
    private const int VkControl = 0x11;
    private const int VkLControl = 0xA2;
    private const int VkRControl = 0xA3;

    private readonly DispatcherTimer _frameTimer;

    private IntPtr _hwnd;
    private double _dpiScaleX = 1.0;
    private double _dpiScaleY = 1.0;

    private double _zoom = 3.0;
    private double _lensDiameterDip = 260;
    private MagnifierShape _shape = MagnifierShape.Circle;
    private bool _pixelMode;
    private bool _isFrozen;
    private NativePoint _frozenPoint;

    private bool _wasMiddleDown;
    private bool _wasCtrlDown;
    private bool _ctrlCombinedWithOtherKey;
    private bool _isClosed;

    public event Action<bool>? FrozenChanged;

    // Reusable capture buffers to avoid per-frame allocations at 60fps
    private Drawing.Bitmap? _captureBitmap;
    private WriteableBitmap? _wpfBitmap;
    private byte[]? _pixelBuffer;
    private int _bufferWidth;
    private int _bufferHeight;

    public MagnifierLensWindow()
    {
        InitializeComponent();

        _frameTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _frameTimer.Tick += FrameTimer_Tick;
    }

    public double Zoom => _zoom;

    public double SetZoom(double newZoom)
    {
        if (_isClosed)
        {
            return _zoom;
        }

        _zoom = Math.Clamp(Math.Round(newZoom, 1), 1.5, 10.0);
        UpdateBadgeText();
        if (_isFrozen)
        {
            CaptureAndRenderAt(_frozenPoint, moveWindow: false);
        }
        else
        {
            CaptureAndRenderAtCursor();
        }

        return _zoom;
    }

    public void SetShape(MagnifierShape shape)
    {
        if (_isClosed)
        {
            return;
        }

        _shape = shape;
        ApplyLensGeometry();
    }

    public void SetLensSize(double diameterDip)
    {
        if (_isClosed)
        {
            return;
        }

        _lensDiameterDip = Math.Clamp(diameterDip, 180, 420);
        LensHost.Width = _lensDiameterDip;
        LensHost.Height = _lensDiameterDip;
        ApplyLensGeometry();
        UpdateLayout();

        if (_isFrozen)
        {
            CaptureAndRenderAt(_frozenPoint, moveWindow: true);
        }
        else
        {
            CaptureAndRenderAtCursor();
        }
    }

    public void SetPixelMode(bool pixelMode)
    {
        _pixelMode = pixelMode;
        RenderOptions.SetBitmapScalingMode(
            MagnifiedImage,
            pixelMode ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        CrosshairOverlay.Visibility = pixelMode ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetFrozen(bool frozen)
    {
        if (_isFrozen == frozen)
        {
            return;
        }

        _isFrozen = frozen;
        if (frozen && GetCursorPos(out NativePoint pt))
        {
            _frozenPoint = pt;
        }

        OuterBezel.BorderBrush = new SolidColorBrush(
            frozen ? Color.FromRgb(250, 204, 21) : Color.FromRgb(56, 189, 248));
        ZoomBadge.BorderBrush = OuterBezel.BorderBrush;
        UpdateBadgeText();
        FrozenChanged?.Invoke(frozen);
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd != IntPtr.Zero)
        {
            // Click-through, no-activate, hidden from Alt+Tab
            int exStyle = GetWindowLong(_hwnd, GwlExStyle);
            exStyle |= WsExTransparent | WsExToolWindow | WsExNoActivate;
            SetWindowLong(_hwnd, GwlExStyle, exStyle);

            // Exclude this magnifier window from desktop capture (prevents Hall-of-Mirrors!)
            SetWindowDisplayAffinity(_hwnd, WdaExcludeFromCapture);
        }

        PresentationSource? source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            _dpiScaleX = source.CompositionTarget.TransformToDevice.M11;
            _dpiScaleY = source.CompositionTarget.TransformToDevice.M22;
        }

        // Seed input states so keys still held from Ctrl+Alt+M hotkey launch never auto-freeze on first tick.
        _wasCtrlDown = (GetAsyncKeyState(VkControl) & 0x8000) != 0;
        _ctrlCombinedWithOtherKey = _wasCtrlDown;
        _wasMiddleDown = (GetAsyncKeyState(VkMButton) & 0x8000) != 0;

        ApplyLensGeometry();
        UpdateBadgeText();
        CaptureAndRenderAtCursor();
        _frameTimer.Start();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _dpiScaleX = newDpi.DpiScaleX;
        _dpiScaleY = newDpi.DpiScaleY;
    }

    private void ApplyLensGeometry()
    {
        double innerSize = Math.Max(10, _lensDiameterDip - 9);
        if (_shape == MagnifierShape.Circle)
        {
            double radius = _lensDiameterDip / 2.0;
            OuterBezel.CornerRadius = new CornerRadius(radius);
            InnerRim.CornerRadius = new CornerRadius(Math.Max(0, radius - 2));
            ImageClipHost.Clip = new EllipseGeometry(
                new Point(innerSize / 2.0, innerSize / 2.0),
                innerSize / 2.0,
                innerSize / 2.0);
        }
        else
        {
            OuterBezel.CornerRadius = new CornerRadius(14);
            InnerRim.CornerRadius = new CornerRadius(12);
            ImageClipHost.Clip = new RectangleGeometry(new Rect(0, 0, innerSize, innerSize), 11, 11);
        }
    }

    private void UpdateBadgeText()
    {
        ZoomBadgeText.Text = _isFrozen ? $"{_zoom:0.#}x • DONUK" : $"{_zoom:0.#}x";
    }

    private void FrameTimer_Tick(object? sender, EventArgs e)
    {
        CheckFreezeShortcuts();

        if (_isFrozen)
        {
            return;
        }

        CaptureAndRenderAtCursor();
    }

    private void CheckFreezeShortcuts()
    {
        // Middle mouse click toggles freeze right where cursor is pointing
        bool middleDown = (GetAsyncKeyState(VkMButton) & 0x8000) != 0;
        if (middleDown && !_wasMiddleDown)
        {
            SetFrozen(!_isFrozen);
        }

        _wasMiddleDown = middleDown;

        // Clean solo Ctrl tap (without any other key) toggles freeze right where cursor is pointing
        bool ctrlDown = (GetAsyncKeyState(VkControl) & 0x8000) != 0;
        bool otherKeyDown = IsAnyNonControlKeyPressed();

        if (ctrlDown && !_wasCtrlDown)
        {
            _ctrlCombinedWithOtherKey = otherKeyDown;
        }
        else if (ctrlDown && _wasCtrlDown && otherKeyDown)
        {
            _ctrlCombinedWithOtherKey = true;
        }
        else if (!ctrlDown && _wasCtrlDown && !_ctrlCombinedWithOtherKey)
        {
            SetFrozen(!_isFrozen);
        }

        _wasCtrlDown = ctrlDown;
    }

    private void CaptureAndRenderAtCursor()
    {
        if (!GetCursorPos(out NativePoint cursor))
        {
            return;
        }

        CaptureAndRenderAt(cursor, moveWindow: true);
    }

    private void CaptureAndRenderAt(NativePoint cursor, bool moveWindow)
    {
        if (_isClosed)
        {
            return;
        }

        int lensPhysW = Math.Max(32, (int)Math.Round(_lensDiameterDip * _dpiScaleX));
        int lensPhysH = Math.Max(32, (int)Math.Round(_lensDiameterDip * _dpiScaleY));

        int sampleW = Math.Max(8, (int)Math.Round(lensPhysW / _zoom));
        int sampleH = Math.Max(8, (int)Math.Round(lensPhysH / _zoom));

        EnsureBuffers(sampleW, sampleH);

        int srcX = cursor.X - (sampleW / 2);
        int srcY = cursor.Y - (sampleH / 2);

        // Fast GDI BitBlt from desktop DC into reusable bitmap; clear first so out-of-bounds monitor edges never show stale pixels.
        IntPtr desktopDc = GetDC(IntPtr.Zero);
        if (desktopDc != IntPtr.Zero)
        {
            try
            {
                if (_captureBitmap is null || _wpfBitmap is null || _pixelBuffer is null)
                {
                    return;
                }

                using Drawing.Graphics g = Drawing.Graphics.FromImage(_captureBitmap);
                g.Clear(Drawing.Color.FromArgb(255, 21, 24, 32));
                IntPtr targetDc = g.GetHdc();
                try
                {
                    BitBlt(targetDc, 0, 0, sampleW, sampleH, desktopDc, srcX, srcY, Srccopy);
                }
                finally
                {
                    g.ReleaseHdc(targetDc);
                }
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, desktopDc);
            }

            if (_captureBitmap is null || _wpfBitmap is null || _pixelBuffer is null)
            {
                return;
            }

            DrawingImaging.BitmapData data = _captureBitmap.LockBits(
                new Drawing.Rectangle(0, 0, sampleW, sampleH),
                DrawingImaging.ImageLockMode.ReadOnly,
                DrawingImaging.PixelFormat.Format32bppArgb);

            try
            {
                int rowBytes = sampleW * 4;
                for (int y = 0; y < sampleH; y++)
                {
                    IntPtr rowPtr = IntPtr.Add(data.Scan0, y * data.Stride);
                    Marshal.Copy(rowPtr, _pixelBuffer, y * rowBytes, rowBytes);
                }
            }
            finally
            {
                _captureBitmap.UnlockBits(data);
            }

            // Ensure alpha channel is 255 for clean opaque rendering inside the lens
            for (int i = 3; i < _pixelBuffer.Length; i += 4)
            {
                _pixelBuffer[i] = 255;
            }

            _wpfBitmap.WritePixels(
                new Int32Rect(0, 0, sampleW, sampleH),
                _pixelBuffer,
                sampleW * 4,
                0);
        }

        // Center lens window cleanly over the physical mouse cursor
        if (moveWindow && _hwnd != IntPtr.Zero)
        {
            int totalWinPhysW = (int)Math.Round((_lensDiameterDip + 32) * _dpiScaleX);
            int totalWinPhysH = (int)Math.Round((_lensDiameterDip + 32) * _dpiScaleY);

            int winLeft = cursor.X - (totalWinPhysW / 2);
            int winTop = cursor.Y - (totalWinPhysH / 2);

            SetWindowPos(
                _hwnd,
                IntPtr.Zero,
                winLeft,
                winTop,
                0,
                0,
                SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpShowWindow);
        }
    }

    private void EnsureBuffers(int width, int height)
    {
        if (_bufferWidth == width && _bufferHeight == height && _captureBitmap is not null && _wpfBitmap is not null)
        {
            return;
        }

        _captureBitmap?.Dispose();
        _captureBitmap = new Drawing.Bitmap(width, height, DrawingImaging.PixelFormat.Format32bppArgb);
        _pixelBuffer = new byte[width * height * 4];
        _wpfBitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        _bufferWidth = width;
        _bufferHeight = height;

        MagnifiedImage.Source = _wpfBitmap;
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _isClosed = true;
        _frameTimer.Stop();
        _captureBitmap?.Dispose();
        _captureBitmap = null;
    }

    private static bool IsAnyNonControlKeyPressed()
    {
        int[] mouseVks = [0x01, 0x02, 0x04, 0x05, 0x06];
        foreach (int vk in mouseVks)
        {
            if ((GetAsyncKeyState(vk) & 0x8000) != 0)
            {
                return true;
            }
        }

        for (int vk = 0x08; vk <= 0xFE; vk++)
        {
            if (vk is VkControl or VkLControl or VkRControl)
            {
                continue;
            }

            if ((GetAsyncKeyState(vk) & 0x8000) != 0)
            {
                return true;
            }
        }

        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(
        IntPtr hdcDest,
        int nXDest,
        int nYDest,
        int nWidth,
        int nHeight,
        IntPtr hdcSrc,
        int nXSrc,
        int nYSrc,
        int dwRop);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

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
