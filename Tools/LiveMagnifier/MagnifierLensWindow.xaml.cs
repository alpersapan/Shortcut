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
    private const int WhMouseLl = 14;
    private const int WmMouseWheel = 0x020A;
    private const int VkMButton = 0x04;
    private const int VkControl = 0x11;
    private const int VkLControl = 0xA2;
    private const int VkRControl = 0xA3;

    private readonly DispatcherTimer _frameTimer;
    private readonly LowLevelMouseProc _mouseWheelHookProc;
    private IntPtr _mouseHookHandle;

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
    private int _lastCursorX = int.MinValue;
    private int _lastCursorY = int.MinValue;
    private int _stationaryTickCount;

    private static readonly SolidColorBrush FrozenBezelBrush = CreateFrozenBrush(250, 204, 21);
    private static readonly SolidColorBrush LiveBezelBrush = CreateFrozenBrush(56, 189, 248);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private Color _centerColor = Colors.Transparent;
    private string _centerHex = "#000000";

    public event Action<bool>? FrozenChanged;
    public event Action<double>? ZoomChanged;
    public event Action<Color, string>? CenterColorChanged;

    // Reusable capture buffers to avoid per-frame allocations at 60fps
    private Drawing.Bitmap? _captureBitmap;
    private WriteableBitmap? _wpfBitmap;
    private byte[]? _pixelBuffer;
    private int _bufferWidth;
    private int _bufferHeight;

    public MagnifierLensWindow()
    {
        InitializeComponent();

        _mouseWheelHookProc = MouseWheelHookProc;
        _frameTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _frameTimer.Tick += FrameTimer_Tick;
    }

    public double Zoom => _zoom;
    public string CenterHex => _centerHex;

    public bool TryCopyMagnifiedImage()
    {
        if (_wpfBitmap is null)
        {
            return false;
        }

        try
        {
            int targetSize = Math.Max(128, (int)Math.Round(_lensDiameterDip * _dpiScaleX));
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                RenderOptions.SetBitmapScalingMode(
                    dv,
                    _pixelMode ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
                dc.DrawImage(_wpfBitmap, new Rect(0, 0, targetSize, targetSize));
            }

            var rtb = new RenderTargetBitmap(targetSize, targetSize, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            Clipboard.SetImage(rtb);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public double SetZoom(double newZoom)
    {
        if (_isClosed)
        {
            return _zoom;
        }

        _zoom = Math.Clamp(Math.Round(newZoom, 1), 1.5, 10.0);
        UpdateBadgeText();
        ZoomChanged?.Invoke(_zoom);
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

        OuterBezel.BorderBrush = frozen ? FrozenBezelBrush : LiveBezelBrush;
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
        _mouseHookHandle = SetWindowsHookEx(WhMouseLl, _mouseWheelHookProc, IntPtr.Zero, 0);
        _frameTimer.Start();
    }

    private IntPtr MouseWheelHookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !_isClosed && wParam == (IntPtr)WmMouseWheel)
        {
            bool ctrlDown = (GetAsyncKeyState(VkControl) & 0x8000) != 0;
            if (ctrlDown)
            {
                _ctrlCombinedWithOtherKey = true;
                MsLlHookStruct info = Marshal.PtrToStructure<MsLlHookStruct>(lParam);
                short delta = (short)((info.MouseData >> 16) & 0xFFFF);
                if (delta != 0)
                {
                    double step = delta > 0
                        ? (_zoom >= 4.0 ? 1.0 : 0.5)
                        : -(_zoom > 4.0 ? 1.0 : 0.5);
                    Dispatcher.BeginInvoke(() => SetZoom(_zoom + step));
                    return (IntPtr)1;
                }
            }
        }

        return CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);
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

        if (!GetCursorPos(out NativePoint cursor))
        {
            return;
        }

        // Full 60fps while moving the cursor; drop to ~20fps when stationary to save CPU while still updating live content.
        bool moved = cursor.X != _lastCursorX || cursor.Y != _lastCursorY;
        if (!moved)
        {
            _stationaryTickCount++;
            if (_stationaryTickCount % 3 != 0)
            {
                return;
            }
        }
        else
        {
            _lastCursorX = cursor.X;
            _lastCursorY = cursor.Y;
            _stationaryTickCount = 0;
        }

        CaptureAndRenderAt(cursor, moveWindow: moved);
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

        // Clean solo Ctrl tap (without any other key) toggles freeze right where cursor is pointing.
        // Only scan other keys when Ctrl is physically pressed (avoids ~15,000 P/Invokes/sec when idle!).
        bool ctrlDown = (GetAsyncKeyState(VkControl) & 0x8000) != 0;
        bool otherKeyDown = ctrlDown && IsAnyNonControlKeyPressed();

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

            // Sample center pixel color for instant HEX display/copy
            int centerIdx = (((sampleH / 2) * sampleW) + (sampleW / 2)) * 4;
            if (centerIdx >= 0 && centerIdx + 2 < _pixelBuffer.Length)
            {
                Color c = Color.FromRgb(_pixelBuffer[centerIdx + 2], _pixelBuffer[centerIdx + 1], _pixelBuffer[centerIdx]);
                if (c != _centerColor)
                {
                    _centerColor = c;
                    _centerHex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
                    CenterColorChanged?.Invoke(c, _centerHex);
                }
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
        if (_mouseHookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHookHandle);
            _mouseHookHandle = IntPtr.Zero;
        }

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

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsLlHookStruct
    {
        public NativePoint Pt;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr DwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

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
