using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Shortcut.Core;
using Drawing = System.Drawing;

namespace Shortcut.Tools.ScreenCapture;

public partial class ScreenCaptureView : UserControl
{
    private abstract record StudioAction;
    private sealed record AddAnnotationAction(CaptureAnnotation Annotation) : StudioAction;
    private sealed record MoveAnnotationAction(int Index, Drawing.PointF OldStart, Drawing.PointF OldEnd, Drawing.PointF NewStart, Drawing.PointF NewEnd) : StudioAction;
    private sealed record ChangeColorAnnotationAction(int Index, Drawing.Color OldColor, Drawing.Color NewColor) : StudioAction;
    private sealed record DeleteAnnotationAction(int Index, CaptureAnnotation Annotation) : StudioAction;
    private sealed record EditTextAnnotationAction(int Index, string OldText, string NewText) : StudioAction;
    private sealed record ClearAnnotationsAction(List<CaptureAnnotation> Removed) : StudioAction;
    private sealed record CropImageAction(
        CapturedImageInfo OldBase,
        List<CaptureAnnotation> OldAnnotations,
        CapturedImageInfo NewBase,
        List<CaptureAnnotation> NewAnnotations) : StudioAction;

    private static readonly SolidColorBrush CropBorderBrush = CreateFrozenBrush(255, 56, 189, 248);
    private static readonly SolidColorBrush CropFillBrush = CreateFrozenBrush(45, 56, 189, 248);
    private static readonly SolidColorBrush PixelateBorderBrush = CreateFrozenBrush(255, 167, 139, 250);
    private static readonly SolidColorBrush PixelateFillBrush = CreateFrozenBrush(65, 124, 92, 252);

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private readonly IToolHost _host;
    private readonly List<CaptureAnnotation> _annotations = [];
    private readonly Stack<StudioAction> _undoStack = [];
    private readonly Stack<StudioAction> _redoStack = [];
    private readonly DispatcherTimer _exportDebounceTimer;
    private readonly DispatcherTimer _feedbackTimer;

    private CapturedImageInfo? _baseImage;
    private Drawing.Bitmap? _compositeBitmap;
    private byte[]? _exportBytes;
    private BitmapSource? _exportPreview;

    private int _scalePercent = 100;
    private double _canvasZoom = 1.0;
    private bool _isCapturing;
    private bool _isDrawing;
    private bool _isMovingAnnotation;
    private int _resizingHandleIndex; // 0 = move, 1 = Handle1 (Start/TopLeft), 2 = Handle2 (End/BottomRight)
    private int _selectedAnnotationIndex = -1;
    private int? _editingTextAnnotationIndex;
    private Drawing.PointF _moveOriginStart;
    private Drawing.PointF _moveOriginEnd;
    private Drawing.PointF _movePointerDownImage;
    private DateTime _lastDragPreviewUtc = DateTime.MinValue;
    private Point _dragStartDisplay;
    private Drawing.PointF _dragStartImage;
    private Drawing.PointF? _pendingTextImagePoint;

    public ScreenCaptureView(IToolHost host)
    {
        _host = host;
        InitializeComponent();

        _exportDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(130) };
        _exportDebounceTimer.Tick += (_, _) =>
        {
            _exportDebounceTimer.Stop();
            RebuildCompositeAndExport();
        };

        _feedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _feedbackTimer.Tick += (_, _) =>
        {
            _feedbackTimer.Stop();
            FeedbackText.Text = string.Empty;
        };

        InlineTextBox.LostKeyboardFocus += (_, _) => CancelInlineTextPrompt();
        ImageStageGrid.LostMouseCapture += (_, _) => CancelLiveDrawing();

        if (Application.Current is not null)
        {
            Application.Current.Exit += (_, _) => DisposeBitmaps();
        }
    }

    public void OnShown()
    {
        CancelInlineTextPrompt();
        Dispatcher.BeginInvoke(() => Focus());
    }

    public void OnHidden()
    {
        CancelInlineTextPrompt();
        CancelLiveDrawing();
    }

    public async Task<bool> CaptureRegionDirectAsync(bool waitBeforeCapture)
    {
        if (_isCapturing || Dispatcher.HasShutdownStarted)
        {
            return false;
        }

        _isCapturing = true;
        try
        {
            if (waitBeforeCapture)
            {
                await Task.Delay(110);
            }

            if (Dispatcher.HasShutdownStarted)
            {
                return false;
            }

            var overlay = new RegionCaptureOverlayWindow();
            bool? result = overlay.ShowDialog();

            if (result == true && overlay.CapturedBitmap is not null)
            {
                using Drawing.Bitmap captured = overlay.CapturedBitmap;
                CapturedImageInfo info = ScreenCaptureService.CreateFromBitmap(
                    captured,
                    $"alinti-{DateTime.Now:HHmmss}");
                LoadBaseImage(info);
                ShowFeedback($"Bölge yakalandı ({info.Bitmap.Width} × {info.Bitmap.Height} px) ✓");
                return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            ShowFeedback($"Ekran yakalanamadı: {ex.Message}");
            return false;
        }
        finally
        {
            _isCapturing = false;
        }
    }

    private void CancelInlineTextPrompt()
    {
        InlineTextPrompt.Visibility = Visibility.Collapsed;
        _pendingTextImagePoint = null;
        _editingTextAnnotationIndex = null;
    }

    private void CancelLiveDrawing()
    {
        _isDrawing = false;
        if (_isMovingAnnotation)
        {
            _isMovingAnnotation = false;
            if (_selectedAnnotationIndex >= 0 && _selectedAnnotationIndex < _annotations.Count)
            {
                _annotations[_selectedAnnotationIndex] = _annotations[_selectedAnnotationIndex] with
                {
                    Start = _moveOriginStart,
                    End = _moveOriginEnd
                };
                RenderCompositePreviewOnly();
                UpdateSelectionOverlay();
            }
        }

        LiveRectPreview.Visibility = Visibility.Collapsed;
        LiveArrowPreview.Visibility = Visibility.Collapsed;
    }

    private void DisposeBitmaps()
    {
        _exportDebounceTimer.Stop();
        _feedbackTimer.Stop();
        ClearHistoryStacks();
        _compositeBitmap?.Dispose();
        _compositeBitmap = null;
        _baseImage?.Bitmap.Dispose();
        _baseImage = null;
    }

    private void ClearHistoryStacks()
    {
        var liveBase = _baseImage?.Bitmap;
        var disposed = new HashSet<Drawing.Bitmap>();

        void DisposeStack(Stack<StudioAction> stack)
        {
            while (stack.Count > 0)
            {
                if (stack.Pop() is CropImageAction crop)
                {
                    if (!ReferenceEquals(crop.OldBase.Bitmap, liveBase) && disposed.Add(crop.OldBase.Bitmap))
                    {
                        crop.OldBase.Bitmap.Dispose();
                    }

                    if (!ReferenceEquals(crop.NewBase.Bitmap, liveBase) && disposed.Add(crop.NewBase.Bitmap))
                    {
                        crop.NewBase.Bitmap.Dispose();
                    }
                }
            }
        }

        DisposeStack(_undoStack);
        DisposeStack(_redoStack);
    }

    private void ClearRedoStack()
    {
        var liveBase = _baseImage?.Bitmap;
        var undoReferenced = new HashSet<Drawing.Bitmap>();
        foreach (StudioAction act in _undoStack)
        {
            if (act is CropImageAction c)
            {
                undoReferenced.Add(c.OldBase.Bitmap);
                undoReferenced.Add(c.NewBase.Bitmap);
            }
        }

        while (_redoStack.Count > 0)
        {
            if (_redoStack.Pop() is CropImageAction crop)
            {
                if (!ReferenceEquals(crop.NewBase.Bitmap, liveBase) && !undoReferenced.Contains(crop.NewBase.Bitmap))
                {
                    crop.NewBase.Bitmap.Dispose();
                }

                if (!ReferenceEquals(crop.OldBase.Bitmap, liveBase) && !undoReferenced.Contains(crop.OldBase.Bitmap))
                {
                    crop.OldBase.Bitmap.Dispose();
                }
            }
        }
    }

    public bool HandleKeyDown(KeyEventArgs e)
    {
        if (InlineTextPrompt.Visibility == Visibility.Visible)
        {
            return false;
        }

        if (e.Key == Key.Escape)
        {
            _host.RequestClose();
            return true;
        }

        if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.None && e.OriginalSource is not TextBox)
        {
            _ = CaptureRegionAsync(delaySeconds: 0);
            return true;
        }

        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.None && e.OriginalSource is not TextBox)
        {
            ToolMoveRadio.IsChecked = true;
            return true;
        }

        if ((e.Key == Key.Delete || e.Key == Key.Back) &&
            e.OriginalSource is not TextBox &&
            _selectedAnnotationIndex >= 0 &&
            _selectedAnnotationIndex < _annotations.Count)
        {
            DeleteSelectedAnnotation();
            return true;
        }

        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down &&
            e.OriginalSource is not TextBox &&
            _selectedAnnotationIndex >= 0 &&
            _selectedAnnotationIndex < _annotations.Count)
        {
            float step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10f : 2f;
            float dx = e.Key == Key.Left ? -step : e.Key == Key.Right ? step : 0f;
            float dy = e.Key == Key.Up ? -step : e.Key == Key.Down ? step : 0f;
            NudgeSelectedAnnotation(dx, dy);
            return true;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.V && e.OriginalSource is not TextBox)
        {
            TryPasteFromClipboard();
            return true;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z && e.OriginalSource is not TextBox)
        {
            UndoLastAction();
            return true;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Y && e.OriginalSource is not TextBox)
        {
            RedoLastAction();
            return true;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C && e.OriginalSource is not TextBox && _exportPreview is not null)
        {
            CopyConvertedImage();
            return true;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S && _exportBytes is not null)
        {
            SaveConvertedImage();
            return true;
        }

        return false;
    }

    private async Task CaptureRegionAsync(int delaySeconds)
    {
        if (_isCapturing)
        {
            return;
        }

        _isCapturing = true;
        Window? ownerWindow = Window.GetWindow(this);
        string originalDelayText = DelaySnipButton.Content?.ToString() ?? "⏱ 3 sn Gecikmeli";

        try
        {
            if (delaySeconds > 0)
            {
                for (int remaining = delaySeconds; remaining > 0; remaining--)
                {
                    if (Dispatcher.HasShutdownStarted)
                    {
                        return;
                    }

                    DelaySnipButton.Content = $"⏱ {remaining}...";
                    await Task.Delay(1000);
                }
            }

            if (Dispatcher.HasShutdownStarted)
            {
                return;
            }

            ownerWindow?.Hide();
            await Task.Delay(120);

            var overlay = new RegionCaptureOverlayWindow();
            bool? result = overlay.ShowDialog();

            if (result == true && overlay.CapturedBitmap is not null)
            {
                using Drawing.Bitmap captured = overlay.CapturedBitmap;
                CapturedImageInfo info = ScreenCaptureService.CreateFromBitmap(
                    captured,
                    $"alinti-{DateTime.Now:HHmmss}");
                LoadBaseImage(info);
                ShowFeedback($"Bölge yakalandı ({info.Bitmap.Width} × {info.Bitmap.Height} px) ✓");
            }
        }
        catch (Exception ex)
        {
            ShowFeedback($"Ekran yakalanamadı: {ex.Message}");
        }
        finally
        {
            DelaySnipButton.Content = originalDelayText;
            RestoreOwnerWindow(ownerWindow);
            _isCapturing = false;
            Focus();
        }
    }

    private async Task CaptureFullScreenAsync()
    {
        if (_isCapturing)
        {
            return;
        }

        _isCapturing = true;
        Window? ownerWindow = Window.GetWindow(this);

        try
        {
            ownerWindow?.Hide();
            await Task.Delay(130);

            using Drawing.Bitmap full = ScreenCaptureService.CaptureFullVirtualScreen();
            CapturedImageInfo info = ScreenCaptureService.CreateFromBitmap(
                full,
                $"ekran-{DateTime.Now:HHmmss}");
            LoadBaseImage(info);
            ShowFeedback($"Tam ekran yakalandı ({info.Bitmap.Width} × {info.Bitmap.Height} px) ✓");
        }
        catch (Exception ex)
        {
            ShowFeedback($"Tam ekran yakalanamadı: {ex.Message}");
        }
        finally
        {
            RestoreOwnerWindow(ownerWindow);
            _isCapturing = false;
            Focus();
        }
    }

    private void RestoreOwnerWindow(Window? ownerWindow)
    {
        if (ownerWindow is null ||
            Dispatcher.HasShutdownStarted ||
            PresentationSource.FromVisual(ownerWindow) is null)
        {
            return;
        }

        try
        {
            ownerWindow.Show();
            ownerWindow.Activate();
        }
        catch (InvalidOperationException)
        {
            // Owner window was closed during shutdown.
        }
    }

    private void LoadBaseImage(CapturedImageInfo info)
    {
        ClearHistoryStacks();
        _baseImage?.Bitmap.Dispose();
        _baseImage = info;
        _annotations.Clear();
        _selectedAnnotationIndex = -1;
        _scalePercent = 100;
        SetCanvasZoom(1.0);

        EmptyStatePanel.Visibility = Visibility.Collapsed;
        InlineTextPrompt.Visibility = Visibility.Collapsed;

        PinButton.IsEnabled = true;
        CopyImageButton.IsEnabled = true;
        SaveButton.IsEnabled = true;
        CopyBase64Button.IsEnabled = true;
        UpdateAnnotationActionButtons();

        RebuildCompositeAndExport();
    }

    private void RebuildCompositeAndExport()
    {
        if (_baseImage is null)
        {
            return;
        }

        try
        {
            BeautifyOptions beautify = GetBeautifyOptions();
            Drawing.Bitmap newComposite = ScreenCaptureService.RenderComposite(_baseImage.Bitmap, _annotations, beautify);
            Drawing.Bitmap? oldComposite = _compositeBitmap;
            _compositeBitmap = newComposite;
            oldComposite?.Dispose();

            CaptureExportFormat format = GetSelectedExportFormat();
            int targetW = Math.Max(1, (int)Math.Round(_compositeBitmap.Width * (_scalePercent / 100.0)));
            int targetH = Math.Max(1, (int)Math.Round(_compositeBitmap.Height * (_scalePercent / 100.0)));
            int quality = (int)Math.Round(QualitySlider.Value);

            var options = new CaptureExportOptions(format, targetW, targetH, quality);
            _exportBytes = ScreenCaptureService.Export(_compositeBitmap, options);
            _exportPreview = ScreenCaptureService.BytesToWpfBitmap(_exportBytes, format);

            // Keep the interactive canvas aspect-ratio true even when exporting square multi-res ICO.
            PreviewImage.Source = format == CaptureExportFormat.Ico
                ? ScreenCaptureService.BitmapToWpfSource(_compositeBitmap)
                : _exportPreview;

            string dimLabel = format == CaptureExportFormat.Ico
                ? "16–256 px (Çoklu İkon)"
                : $"{targetW} × {targetH} px";

            string fmtLabel = format == CaptureExportFormat.Jpeg
                ? $"JPG (%{quality})"
                : ScreenCaptureService.GetFormatLabel(format);

            OutputDimensionsText.Text = $"{dimLabel}  •  {fmtLabel}";
            OutputSizeText.Text = $"Boyut: {ScreenCaptureService.FormatByteSize(_exportBytes.LongLength)}";
            UpdateSelectionOverlay();
        }
        catch (Exception ex)
        {
            ShowFeedback($"İşleme hatası: {ex.Message}");
        }
    }

    private void RenderCompositePreviewOnly()
    {
        if (_baseImage is null)
        {
            return;
        }

        try
        {
            BeautifyOptions beautify = GetBeautifyOptions();
            Drawing.Bitmap newComposite = ScreenCaptureService.RenderComposite(_baseImage.Bitmap, _annotations, beautify);
            Drawing.Bitmap? oldComposite = _compositeBitmap;
            _compositeBitmap = newComposite;
            oldComposite?.Dispose();
            PreviewImage.Source = ScreenCaptureService.BitmapToWpfSource(_compositeBitmap);
        }
        catch
        {
            // Ignore transient preview errors while dragging.
        }
    }

    private bool TryMapBaseImageRectToDisplay(Drawing.RectangleF imgRect, out Rect displayRect)
    {
        displayRect = Rect.Empty;
        if (_baseImage is null || _compositeBitmap is null || PreviewImage.ActualWidth <= 0 || PreviewImage.ActualHeight <= 0)
        {
            return false;
        }

        BeautifyOptions beautify = GetBeautifyOptions();
        double offsetX = beautify.Enabled ? beautify.Padding : 0;
        double offsetY = beautify.Enabled ? beautify.Padding : 0;

        double scaleX = PreviewImage.ActualWidth / _compositeBitmap.Width;
        double scaleY = PreviewImage.ActualHeight / _compositeBitmap.Height;

        double x = (imgRect.Left + offsetX) * scaleX;
        double y = (imgRect.Top + offsetY) * scaleY;
        double w = Math.Max(8, imgRect.Width * scaleX);
        double h = Math.Max(8, imgRect.Height * scaleY);
        displayRect = new Rect(x, y, w, h);
        return true;
    }

    private void UpdateSelectionOverlay()
    {
        if (SelectionOutlineRect is null || ResizeHandle1 is null || ResizeHandle2 is null)
        {
            return;
        }

        if (ToolMoveRadio.IsChecked != true ||
            _baseImage is null ||
            _selectedAnnotationIndex < 0 ||
            _selectedAnnotationIndex >= _annotations.Count)
        {
            SelectionOutlineRect.Visibility = Visibility.Collapsed;
            ResizeHandle1.Visibility = Visibility.Collapsed;
            ResizeHandle2.Visibility = Visibility.Collapsed;
            return;
        }

        CaptureAnnotation selected = _annotations[_selectedAnnotationIndex];
        Drawing.RectangleF imgBounds = ScreenCaptureService.GetAnnotationBounds(
            selected,
            _baseImage.Bitmap.Width,
            _baseImage.Bitmap.Height);
        imgBounds.Inflate(4f, 4f);

        if (TryMapBaseImageRectToDisplay(imgBounds, out Rect displayRect))
        {
            Canvas.SetLeft(SelectionOutlineRect, displayRect.X);
            Canvas.SetTop(SelectionOutlineRect, displayRect.Y);
            SelectionOutlineRect.Width = displayRect.Width;
            SelectionOutlineRect.Height = displayRect.Height;
            SelectionOutlineRect.Visibility = Visibility.Visible;

            if (TryGetResizeHandleDisplayPoints(selected, out Point h1, out Point h2))
            {
                Canvas.SetLeft(ResizeHandle1, h1.X - 5.5);
                Canvas.SetTop(ResizeHandle1, h1.Y - 5.5);
                ResizeHandle1.Visibility = Visibility.Visible;

                Canvas.SetLeft(ResizeHandle2, h2.X - 5.5);
                Canvas.SetTop(ResizeHandle2, h2.Y - 5.5);
                ResizeHandle2.Visibility = Visibility.Visible;
            }
            else
            {
                ResizeHandle1.Visibility = Visibility.Collapsed;
                ResizeHandle2.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            SelectionOutlineRect.Visibility = Visibility.Collapsed;
            ResizeHandle1.Visibility = Visibility.Collapsed;
            ResizeHandle2.Visibility = Visibility.Collapsed;
        }
    }

    private bool TryGetResizeHandleDisplayPoints(CaptureAnnotation ann, out Point handle1, out Point handle2)
    {
        handle1 = default;
        handle2 = default;

        if (_baseImage is null || _compositeBitmap is null || PreviewImage.ActualWidth <= 0 || PreviewImage.ActualHeight <= 0)
        {
            return false;
        }

        if (ann.Kind is AnnotationToolKind.StepBadge or AnnotationToolKind.Text)
        {
            return false;
        }

        Drawing.PointF p1 = ann.Kind == AnnotationToolKind.Arrow
            ? ann.Start
            : new Drawing.PointF(MathF.Min(ann.Start.X, ann.End.X), MathF.Min(ann.Start.Y, ann.End.Y));
        Drawing.PointF p2 = ann.Kind == AnnotationToolKind.Arrow
            ? ann.End
            : new Drawing.PointF(MathF.Max(ann.Start.X, ann.End.X), MathF.Max(ann.Start.Y, ann.End.Y));

        BeautifyOptions beautify = GetBeautifyOptions();
        double offsetX = beautify.Enabled ? beautify.Padding : 0;
        double offsetY = beautify.Enabled ? beautify.Padding : 0;
        double scaleX = PreviewImage.ActualWidth / _compositeBitmap.Width;
        double scaleY = PreviewImage.ActualHeight / _compositeBitmap.Height;

        handle1 = new Point((p1.X + offsetX) * scaleX, (p1.Y + offsetY) * scaleY);
        handle2 = new Point((p2.X + offsetX) * scaleX, (p2.Y + offsetY) * scaleY);
        return true;
    }

    private int HitTestResizeHandles(Point displayPt)
    {
        if (ToolMoveRadio.IsChecked != true ||
            _selectedAnnotationIndex < 0 ||
            _selectedAnnotationIndex >= _annotations.Count)
        {
            return 0;
        }

        if (!TryGetResizeHandleDisplayPoints(_annotations[_selectedAnnotationIndex], out Point h1, out Point h2))
        {
            return 0;
        }

        double maxDistSq = Math.Pow(10.0 / Math.Max(0.5, _canvasZoom), 2);
        double d2 = Math.Pow(displayPt.X - h2.X, 2) + Math.Pow(displayPt.Y - h2.Y, 2);
        if (d2 <= maxDistSq) return 2;

        double d1 = Math.Pow(displayPt.X - h1.X, 2) + Math.Pow(displayPt.Y - h1.Y, 2);
        if (d1 <= maxDistSq) return 1;

        return 0;
    }

    private void SetCanvasZoom(double zoom)
    {
        _canvasZoom = Math.Clamp(zoom, 0.5, 4.0);
        if (CanvasZoomTransform is not null)
        {
            CanvasZoomTransform.ScaleX = _canvasZoom;
            CanvasZoomTransform.ScaleY = _canvasZoom;
        }

        if (CanvasZoomResetButton is not null)
        {
            CanvasZoomResetButton.Content = $"%{(int)Math.Round(_canvasZoom * 100)}";
        }
    }

    private void CanvasScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (ImageStageGrid is null)
        {
            return;
        }

        ImageStageGrid.MaxWidth = Math.Max(140, CanvasScrollViewer.ActualWidth - 26);
        ImageStageGrid.MaxHeight = Math.Max(120, CanvasScrollViewer.ActualHeight - 26);
    }

    private void CanvasScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || _baseImage is null)
        {
            return;
        }

        e.Handled = true;
        double factor = e.Delta > 0 ? 1.15 : (1.0 / 1.15);
        SetCanvasZoom(_canvasZoom * factor);
    }

    private void CanvasZoomResetButton_Click(object sender, RoutedEventArgs e)
    {
        SetCanvasZoom(1.0);
        ShowFeedback("Tuval yakınlaştırması sıfırlandı (%100)");
    }

    private void ColorDot_Click(object sender, RoutedEventArgs e)
    {
        if (ToolMoveRadio.IsChecked != true ||
            _selectedAnnotationIndex < 0 ||
            _selectedAnnotationIndex >= _annotations.Count)
        {
            return;
        }

        Drawing.Color newColor = GetActiveColor();
        Drawing.Color oldColor = _annotations[_selectedAnnotationIndex].Color;
        if (newColor.ToArgb() == oldColor.ToArgb())
        {
            return;
        }

        _annotations[_selectedAnnotationIndex] = _annotations[_selectedAnnotationIndex] with { Color = newColor };
        RecordAction(new ChangeColorAnnotationAction(_selectedAnnotationIndex, oldColor, newColor));
        RebuildCompositeAndExport();
        ShowFeedback("Renk güncellendi ✓");
    }

    private void DeleteSelectedAnnotation()
    {
        if (_selectedAnnotationIndex < 0 || _selectedAnnotationIndex >= _annotations.Count)
        {
            return;
        }

        int idx = _selectedAnnotationIndex;
        CaptureAnnotation removed = _annotations[idx];
        _annotations.RemoveAt(idx);
        _selectedAnnotationIndex = -1;
        RecordAction(new DeleteAnnotationAction(idx, removed));
        RebuildCompositeAndExport();
        ShowFeedback("Seçili çizim silindi (Ctrl+Z ile geri al)");
    }

    private void NudgeSelectedAnnotation(float dx, float dy)
    {
        if (_selectedAnnotationIndex < 0 || _selectedAnnotationIndex >= _annotations.Count)
        {
            return;
        }

        CaptureAnnotation current = _annotations[_selectedAnnotationIndex];
        CaptureAnnotation moved = ScreenCaptureService.OffsetAnnotation(current, dx, dy);
        _annotations[_selectedAnnotationIndex] = moved;
        RecordAction(new MoveAnnotationAction(_selectedAnnotationIndex, current.Start, current.End, moved.Start, moved.End));
        RebuildCompositeAndExport();
    }

    private AnnotationToolKind GetActiveTool()
    {
        if (ToolArrowRadio.IsChecked == true) return AnnotationToolKind.Arrow;
        if (ToolRectRadio.IsChecked == true) return AnnotationToolKind.Rectangle;
        if (ToolHighlightRadio.IsChecked == true) return AnnotationToolKind.Highlighter;
        if (ToolStepRadio.IsChecked == true) return AnnotationToolKind.StepBadge;
        if (ToolTextRadio.IsChecked == true) return AnnotationToolKind.Text;
        return AnnotationToolKind.Pixelate;
    }

    private Drawing.Color GetActiveColor()
    {
        if (ColorYellowRadio.IsChecked == true) return Drawing.Color.FromArgb(250, 204, 21);
        if (ColorBlueRadio.IsChecked == true) return Drawing.Color.FromArgb(56, 189, 248);
        if (ColorGreenRadio.IsChecked == true) return Drawing.Color.FromArgb(74, 222, 128);
        if (ColorWhiteRadio.IsChecked == true) return Drawing.Color.FromArgb(249, 250, 251);
        return Drawing.Color.FromArgb(239, 68, 68);
    }

    private Color GetActiveWpfColor()
    {
        Drawing.Color c = GetActiveColor();
        return Color.FromRgb(c.R, c.G, c.B);
    }

    private BeautifyOptions GetBeautifyOptions()
    {
        bool enabled = BeautifyCheckBox.IsChecked == true;
        BeautifyTheme theme = BeautifyTheme.Midnight;
        if (ThemeOceanRadio.IsChecked == true) theme = BeautifyTheme.Ocean;
        else if (ThemeSunsetRadio.IsChecked == true) theme = BeautifyTheme.Sunset;
        else if (ThemeEmeraldRadio.IsChecked == true) theme = BeautifyTheme.Emerald;
        else if (ThemeLightRadio.IsChecked == true) theme = BeautifyTheme.CleanLight;

        int pad = _baseImage is not null
            ? Math.Clamp(Math.Min(_baseImage.Bitmap.Width, _baseImage.Bitmap.Height) / 14, 24, 56)
            : 40;

        return new BeautifyOptions(enabled, theme, pad, CornerRadius: 14);
    }

    private CaptureExportFormat GetSelectedExportFormat()
    {
        if (FormatJpgRadio.IsChecked == true) return CaptureExportFormat.Jpeg;
        if (FormatIcoRadio.IsChecked == true) return CaptureExportFormat.Ico;
        if (FormatBmpRadio.IsChecked == true) return CaptureExportFormat.Bmp;
        return CaptureExportFormat.Png;
    }

    private bool TryMapDisplayToBaseImage(Point displayPt, out Drawing.PointF imagePt)
    {
        imagePt = default;
        if (_baseImage is null || _compositeBitmap is null || PreviewImage.ActualWidth <= 0 || PreviewImage.ActualHeight <= 0)
        {
            return false;
        }

        double compX = displayPt.X * (_compositeBitmap.Width / PreviewImage.ActualWidth);
        double compY = displayPt.Y * (_compositeBitmap.Height / PreviewImage.ActualHeight);

        BeautifyOptions beautify = GetBeautifyOptions();
        if (beautify.Enabled)
        {
            compX -= beautify.Padding;
            compY -= beautify.Padding;
        }

        float clampedX = (float)Math.Clamp(compX, 0, _baseImage.Bitmap.Width);
        float clampedY = (float)Math.Clamp(compY, 0, _baseImage.Bitmap.Height);
        imagePt = new Drawing.PointF(clampedX, clampedY);
        return true;
    }

    private void UpdateAnnotationActionButtons()
    {
        UndoButton.IsEnabled = _undoStack.Count > 0;
        RedoButton.IsEnabled = _redoStack.Count > 0;
        ClearAnnotationsButton.IsEnabled = _annotations.Count > 0;
    }

    private void RecordAction(StudioAction action)
    {
        ClearRedoStack();
        _undoStack.Push(action);
        UpdateAnnotationActionButtons();
    }

    private void UndoLastAction()
    {
        if (_undoStack.Count == 0)
        {
            return;
        }

        StudioAction action = _undoStack.Pop();
        switch (action)
        {
            case AddAnnotationAction add:
                _annotations.Remove(add.Annotation);
                _selectedAnnotationIndex = -1;
                ShowFeedback("Son çizim geri alındı");
                break;

            case MoveAnnotationAction move:
                if (move.Index >= 0 && move.Index < _annotations.Count)
                {
                    _annotations[move.Index] = _annotations[move.Index] with { Start = move.OldStart, End = move.OldEnd };
                }

                ShowFeedback("Konum/boyut değişikliği geri alındı");
                break;

            case ChangeColorAnnotationAction clr:
                if (clr.Index >= 0 && clr.Index < _annotations.Count)
                {
                    _annotations[clr.Index] = _annotations[clr.Index] with { Color = clr.OldColor };
                }

                ShowFeedback("Renk değişikliği geri alındı");
                break;

            case DeleteAnnotationAction del:
                int insertAt = Math.Clamp(del.Index, 0, _annotations.Count);
                _annotations.Insert(insertAt, del.Annotation);
                _selectedAnnotationIndex = insertAt;
                ShowFeedback("Silinen çizim geri yüklendi");
                break;

            case EditTextAnnotationAction editTxt:
                if (editTxt.Index >= 0 && editTxt.Index < _annotations.Count)
                {
                    _annotations[editTxt.Index] = _annotations[editTxt.Index] with { Text = editTxt.OldText };
                }

                ShowFeedback("Metin değişikliği geri alındı");
                break;

            case ClearAnnotationsAction cleared:
                _annotations.Clear();
                _annotations.AddRange(cleared.Removed);
                ShowFeedback("Temizlenen çizimler geri yüklendi");
                break;

            case CropImageAction crop:
                _baseImage = crop.OldBase;
                _annotations.Clear();
                _annotations.AddRange(crop.OldAnnotations);
                _selectedAnnotationIndex = -1;
                ShowFeedback("Kırpma geri alındı");
                break;
        }

        _redoStack.Push(action);
        UpdateAnnotationActionButtons();
        RebuildCompositeAndExport();
    }

    private void RedoLastAction()
    {
        if (_redoStack.Count == 0)
        {
            return;
        }

        StudioAction action = _redoStack.Pop();
        switch (action)
        {
            case AddAnnotationAction add:
                _annotations.Add(add.Annotation);
                ShowFeedback("Çizim yinelendi");
                break;

            case MoveAnnotationAction move:
                if (move.Index >= 0 && move.Index < _annotations.Count)
                {
                    _annotations[move.Index] = _annotations[move.Index] with { Start = move.NewStart, End = move.NewEnd };
                }

                ShowFeedback("Konum/boyut değişikliği yinelendi");
                break;

            case ChangeColorAnnotationAction clr:
                if (clr.Index >= 0 && clr.Index < _annotations.Count)
                {
                    _annotations[clr.Index] = _annotations[clr.Index] with { Color = clr.NewColor };
                }

                ShowFeedback("Renk değişikliği yinelendi");
                break;

            case DeleteAnnotationAction del:
                if (del.Index >= 0 && del.Index < _annotations.Count)
                {
                    _annotations.RemoveAt(del.Index);
                }

                _selectedAnnotationIndex = -1;
                ShowFeedback("Silme yinelendi");
                break;

            case EditTextAnnotationAction editTxt:
                if (editTxt.Index >= 0 && editTxt.Index < _annotations.Count)
                {
                    _annotations[editTxt.Index] = _annotations[editTxt.Index] with { Text = editTxt.NewText };
                }

                ShowFeedback("Metin değişikliği yinelendi");
                break;

            case ClearAnnotationsAction:
                _annotations.Clear();
                _selectedAnnotationIndex = -1;
                ShowFeedback("Çizimler yeniden temizlendi");
                break;

            case CropImageAction crop:
                _baseImage = crop.NewBase;
                _annotations.Clear();
                _annotations.AddRange(crop.NewAnnotations);
                _selectedAnnotationIndex = -1;
                ShowFeedback("Kırpma yinelendi");
                break;
        }

        _undoStack.Push(action);
        UpdateAnnotationActionButtons();
        RebuildCompositeAndExport();
    }

    private void CopyConvertedImage()
    {
        if (_exportPreview is null)
        {
            return;
        }

        try
        {
            Clipboard.SetImage(_exportPreview);
            ShowFeedback("Görsel panoya kopyalandı ✓");
        }
        catch (Exception ex)
        {
            ShowFeedback($"Panoya kopyalanamadı: {ex.Message}");
        }
    }

    private void SaveConvertedImage()
    {
        if (_baseImage is null || _exportBytes is null)
        {
            return;
        }

        CaptureExportFormat format = GetSelectedExportFormat();
        string ext = ScreenCaptureService.GetFileExtension(format);
        string label = ScreenCaptureService.GetFormatLabel(format);

        var dialog = new SaveFileDialog
        {
            Title = "Ekran Alıntısını Kaydet",
            FileName = $"{_baseImage.SourceName}{ext}",
            Filter = $"{label} Dosyası (*{ext})|*{ext}|Tüm Dosyalar (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                File.WriteAllBytes(dialog.FileName, _exportBytes);
                ShowFeedback($"Kaydedildi: {Path.GetFileName(dialog.FileName)} ✓");
            }
            catch (Exception ex)
            {
                ShowFeedback($"Kaydedilemedi: {ex.Message}");
            }
        }
    }

    private void TryLoadFromFile(string filePath)
    {
        try
        {
            CapturedImageInfo info = ScreenCaptureService.LoadFromFile(filePath);
            LoadBaseImage(info);
            ShowFeedback($"Yüklendi: {Path.GetFileName(filePath)}");
        }
        catch (Exception ex)
        {
            ShowFeedback($"Görsel açılamadı: {ex.Message}");
        }
    }

    private void TryPasteFromClipboard()
    {
        try
        {
            if (Clipboard.ContainsImage())
            {
                BitmapSource? img = Clipboard.GetImage();
                if (img is not null)
                {
                    LoadBaseImage(ScreenCaptureService.LoadFromBitmapSource(img));
                    ShowFeedback("Panodaki görsel yapıştırıldı ✓");
                    return;
                }
            }

            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList();
                if (files.Count > 0 && !string.IsNullOrEmpty(files[0]))
                {
                    TryLoadFromFile(files[0]!);
                    return;
                }
            }

            ShowFeedback("Panoda görsel bulunamadı.");
        }
        catch (Exception ex)
        {
            ShowFeedback($"Pano okunamadı: {ex.Message}");
        }
    }

    private void ScheduleRebuild()
    {
        if (_baseImage is null)
        {
            return;
        }

        _exportDebounceTimer.Stop();
        _exportDebounceTimer.Start();
    }

    private void ShowFeedback(string message)
    {
        FeedbackText.Text = message;
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private async void RegionSnipButton_Click(object sender, RoutedEventArgs e) =>
        await CaptureRegionAsync(delaySeconds: 0);

    private async void FullScreenButton_Click(object sender, RoutedEventArgs e) =>
        await CaptureFullScreenAsync();

    private async void DelaySnipButton_Click(object sender, RoutedEventArgs e) =>
        await CaptureRegionAsync(delaySeconds: 3);

    private void PasteClipboardButton_Click(object sender, RoutedEventArgs e) =>
        TryPasteFromClipboard();

    private void OpenFileButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Görsel Aç",
            Filter = "Görsel Dosyaları (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico|Tüm Dosyalar (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            TryLoadFromFile(dialog.FileName);
        }
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        if (_compositeBitmap is null)
        {
            return;
        }

        BitmapSource pinImage = ScreenCaptureService.BitmapToWpfSource(_compositeBitmap);
        var pinWindow = new PinnedSnipWindow(pinImage);
        pinWindow.Show();
        ShowFeedback("Ekrana sabitlendi (Tekerlek: Yakınlaştır, Çift Tık: Kapat)");
    }

    private void ImageStage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_baseImage is null || InlineTextPrompt.Visibility == Visibility.Visible)
        {
            return;
        }

        Point displayPt = e.GetPosition(PreviewImage);
        if (!TryMapDisplayToBaseImage(displayPt, out Drawing.PointF imgPt))
        {
            return;
        }

        // Move / Reposition / Resize Mode
        if (ToolMoveRadio.IsChecked == true)
        {
            int handleHit = HitTestResizeHandles(displayPt);
            if (handleHit > 0 && _selectedAnnotationIndex >= 0 && _selectedAnnotationIndex < _annotations.Count)
            {
                CaptureAnnotation target = _annotations[_selectedAnnotationIndex];
                if (target.Kind != AnnotationToolKind.Arrow)
                {
                    // Normalize Start=TopLeft, End=BottomRight so Handle1 & Handle2 stay consistent
                    target = target with
                    {
                        Start = new Drawing.PointF(MathF.Min(target.Start.X, target.End.X), MathF.Min(target.Start.Y, target.End.Y)),
                        End = new Drawing.PointF(MathF.Max(target.Start.X, target.End.X), MathF.Max(target.Start.Y, target.End.Y))
                    };
                    _annotations[_selectedAnnotationIndex] = target;
                }

                _resizingHandleIndex = handleHit;
                _isMovingAnnotation = true;
                _moveOriginStart = target.Start;
                _moveOriginEnd = target.End;
                _movePointerDownImage = imgPt;
                _lastDragPreviewUtc = DateTime.MinValue;
                ImageStageGrid.CaptureMouse();
                return;
            }

            int hitIdx = ScreenCaptureService.HitTestAnnotation(
                _annotations,
                imgPt,
                _baseImage.Bitmap.Width,
                _baseImage.Bitmap.Height);

            _selectedAnnotationIndex = hitIdx;
            UpdateSelectionOverlay();

            if (hitIdx < 0)
            {
                return;
            }

            // Double-click on a Text annotation edits it in place!
            if (e.ClickCount == 2 && _annotations[hitIdx].Kind == AnnotationToolKind.Text)
            {
                _editingTextAnnotationIndex = hitIdx;
                _pendingTextImagePoint = _annotations[hitIdx].Start;
                InlineTextBox.Text = _annotations[hitIdx].Text ?? string.Empty;
                InlineTextPrompt.Visibility = Visibility.Visible;
                Dispatcher.BeginInvoke(() =>
                {
                    InlineTextBox.Focus();
                    InlineTextBox.SelectAll();
                    Keyboard.Focus(InlineTextBox);
                });
                return;
            }

            _resizingHandleIndex = 0;
            _isMovingAnnotation = true;
            _moveOriginStart = _annotations[hitIdx].Start;
            _moveOriginEnd = _annotations[hitIdx].End;
            _movePointerDownImage = imgPt;
            _lastDragPreviewUtc = DateTime.MinValue;
            ImageStageGrid.CaptureMouse();
            return;
        }

        if (ToolCropRadio.IsChecked != true)
        {
            AnnotationToolKind activeTool = GetActiveTool();

            if (activeTool == AnnotationToolKind.StepBadge)
            {
                int nextStep = _annotations.Count(a => a.Kind == AnnotationToolKind.StepBadge) + 1;
                var badge = new CaptureAnnotation(
                    AnnotationToolKind.StepBadge,
                    imgPt,
                    imgPt,
                    GetActiveColor(),
                    StepNumber: nextStep);
                _annotations.Add(badge);
                RecordAction(new AddAnnotationAction(badge));
                RebuildCompositeAndExport();
                return;
            }

            if (activeTool == AnnotationToolKind.Text)
            {
                _pendingTextImagePoint = imgPt;
                InlineTextBox.Text = string.Empty;
                InlineTextPrompt.Visibility = Visibility.Visible;
                Dispatcher.BeginInvoke(() =>
                {
                    InlineTextBox.Focus();
                    Keyboard.Focus(InlineTextBox);
                });
                return;
            }
        }

        _isDrawing = true;
        _dragStartDisplay = displayPt;
        _dragStartImage = imgPt;
        ImageStageGrid.CaptureMouse();
        UpdateLiveDrawingPreview(displayPt, GetActiveTool());
    }

    private void ImageStage_MouseMove(object sender, MouseEventArgs e)
    {
        if (_isMovingAnnotation)
        {
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                ImageStageGrid.ReleaseMouseCapture();
                CancelLiveDrawing();
                return;
            }

            if (_selectedAnnotationIndex >= 0 &&
                _selectedAnnotationIndex < _annotations.Count &&
                TryMapDisplayToBaseImage(e.GetPosition(PreviewImage), out Drawing.PointF curImg))
            {
                CaptureAnnotation current = _annotations[_selectedAnnotationIndex];
                if (_resizingHandleIndex == 1)
                {
                    _annotations[_selectedAnnotationIndex] = current with { Start = curImg };
                }
                else if (_resizingHandleIndex == 2)
                {
                    _annotations[_selectedAnnotationIndex] = current with { End = curImg };
                }
                else
                {
                    float dx = curImg.X - _movePointerDownImage.X;
                    float dy = curImg.Y - _movePointerDownImage.Y;
                    _annotations[_selectedAnnotationIndex] = current with
                    {
                        Start = new Drawing.PointF(_moveOriginStart.X + dx, _moveOriginStart.Y + dy),
                        End = new Drawing.PointF(_moveOriginEnd.X + dx, _moveOriginEnd.Y + dy)
                    };
                }

                UpdateSelectionOverlay();

                // Throttle composite raster re-render to ~60fps during drag for smooth zero-lag motion.
                DateTime now = DateTime.UtcNow;
                if ((now - _lastDragPreviewUtc).TotalMilliseconds >= 16)
                {
                    _lastDragPreviewUtc = now;
                    RenderCompositePreviewOnly();
                }
            }

            return;
        }

        if (ToolMoveRadio.IsChecked == true && !_isDrawing && _baseImage is not null)
        {
            Point hoverDisplay = e.GetPosition(PreviewImage);
            int handleHit = HitTestResizeHandles(hoverDisplay);
            if (handleHit > 0)
            {
                ImageStageGrid.Cursor = Cursors.SizeNWSE;
                return;
            }

            if (TryMapDisplayToBaseImage(hoverDisplay, out Drawing.PointF hoverImg))
            {
                int hit = ScreenCaptureService.HitTestAnnotation(
                    _annotations,
                    hoverImg,
                    _baseImage.Bitmap.Width,
                    _baseImage.Bitmap.Height);
                ImageStageGrid.Cursor = hit >= 0 ? Cursors.SizeAll : Cursors.Arrow;
            }

            return;
        }

        if (!_isDrawing)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            ImageStageGrid.ReleaseMouseCapture();
            CancelLiveDrawing();
            return;
        }

        UpdateLiveDrawingPreview(e.GetPosition(PreviewImage), GetActiveTool());
    }

    private void ImageStage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isMovingAnnotation)
        {
            bool wasResize = _resizingHandleIndex > 0;
            _isMovingAnnotation = false;
            _resizingHandleIndex = 0;
            ImageStageGrid.ReleaseMouseCapture();

            if (_selectedAnnotationIndex >= 0 && _selectedAnnotationIndex < _annotations.Count)
            {
                CaptureAnnotation current = _annotations[_selectedAnnotationIndex];
                float deltaStart = MathF.Sqrt(
                    MathF.Pow(current.Start.X - _moveOriginStart.X, 2) +
                    MathF.Pow(current.Start.Y - _moveOriginStart.Y, 2));
                float deltaEnd = MathF.Sqrt(
                    MathF.Pow(current.End.X - _moveOriginEnd.X, 2) +
                    MathF.Pow(current.End.Y - _moveOriginEnd.Y, 2));

                if (deltaStart > 0.5f || deltaEnd > 0.5f)
                {
                    RecordAction(new MoveAnnotationAction(
                        _selectedAnnotationIndex,
                        _moveOriginStart,
                        _moveOriginEnd,
                        current.Start,
                        current.End));
                    RebuildCompositeAndExport();
                    ShowFeedback(wasResize ? "Boyut güncellendi ✓" : "Konum güncellendi ✓");
                }
                else
                {
                    UpdateSelectionOverlay();
                }
            }

            return;
        }

        if (!_isDrawing)
        {
            return;
        }

        _isDrawing = false;
        ImageStageGrid.ReleaseMouseCapture();
        LiveRectPreview.Visibility = Visibility.Collapsed;
        LiveArrowPreview.Visibility = Visibility.Collapsed;

        Point endDisplay = e.GetPosition(PreviewImage);
        if (!TryMapDisplayToBaseImage(endDisplay, out Drawing.PointF endImg))
        {
            return;
        }

        float dist = MathF.Sqrt(MathF.Pow(endImg.X - _dragStartImage.X, 2) + MathF.Pow(endImg.Y - _dragStartImage.Y, 2));
        if (dist < 4f)
        {
            return;
        }

        if (ToolCropRadio.IsChecked == true && _baseImage is not null)
        {
            Drawing.Bitmap? croppedBmp = ScreenCaptureService.CropBitmap(
                _baseImage.Bitmap,
                _dragStartImage,
                endImg,
                out Drawing.Rectangle cropRect);

            if (croppedBmp is null)
            {
                ShowFeedback("Kırpma alanı çok küçük.");
                return;
            }

            CapturedImageInfo oldBase = _baseImage;
            List<CaptureAnnotation> oldAnnotations = [.. _annotations];
            CapturedImageInfo newBase = oldBase with { Bitmap = croppedBmp };

            List<CaptureAnnotation> shifted = oldAnnotations
                .Select(a => a with
                {
                    Start = new Drawing.PointF(a.Start.X - cropRect.X, a.Start.Y - cropRect.Y),
                    End = new Drawing.PointF(a.End.X - cropRect.X, a.End.Y - cropRect.Y)
                })
                .ToList();

            _baseImage = newBase;
            _annotations.Clear();
            _annotations.AddRange(shifted);
            RecordAction(new CropImageAction(oldBase, oldAnnotations, newBase, [.. shifted]));
            RebuildCompositeAndExport();
            ShowFeedback($"Kırpıldı ({cropRect.Width} × {cropRect.Height} px) ✓");
            return;
        }

        AnnotationToolKind tool = GetActiveTool();
        float stroke = _baseImage is not null
            ? Math.Clamp(Math.Min(_baseImage.Bitmap.Width, _baseImage.Bitmap.Height) * 0.005f, 3f, 7f)
            : 4f;

        var annotation = new CaptureAnnotation(
            tool,
            _dragStartImage,
            endImg,
            GetActiveColor(),
            StrokeWidth: stroke);
        _annotations.Add(annotation);
        RecordAction(new AddAnnotationAction(annotation));
        RebuildCompositeAndExport();
    }

    private void UpdateLiveDrawingPreview(Point currentDisplay, AnnotationToolKind tool)
    {
        Color color = GetActiveWpfColor();

        if (ToolCropRadio.IsChecked == true)
        {
            LiveArrowPreview.Visibility = Visibility.Collapsed;
            double cLeft = Math.Min(_dragStartDisplay.X, currentDisplay.X);
            double cTop = Math.Min(_dragStartDisplay.Y, currentDisplay.Y);
            Canvas.SetLeft(LiveRectPreview, cLeft);
            Canvas.SetTop(LiveRectPreview, cTop);
            LiveRectPreview.Width = Math.Max(1, Math.Abs(currentDisplay.X - _dragStartDisplay.X));
            LiveRectPreview.Height = Math.Max(1, Math.Abs(currentDisplay.Y - _dragStartDisplay.Y));
            LiveRectPreview.BorderBrush = CropBorderBrush;
            LiveRectPreview.Background = CropFillBrush;
            LiveRectPreview.Visibility = Visibility.Visible;
            return;
        }

        if (tool == AnnotationToolKind.Arrow)
        {
            LiveRectPreview.Visibility = Visibility.Collapsed;
            var arrowBrush = new SolidColorBrush(color);
            arrowBrush.Freeze();
            LiveArrowPreview.Stroke = arrowBrush;
            LiveArrowPreview.X1 = _dragStartDisplay.X;
            LiveArrowPreview.Y1 = _dragStartDisplay.Y;
            LiveArrowPreview.X2 = currentDisplay.X;
            LiveArrowPreview.Y2 = currentDisplay.Y;
            LiveArrowPreview.Visibility = Visibility.Visible;
            return;
        }

        LiveArrowPreview.Visibility = Visibility.Collapsed;
        double left = Math.Min(_dragStartDisplay.X, currentDisplay.X);
        double top = Math.Min(_dragStartDisplay.Y, currentDisplay.Y);
        double width = Math.Abs(currentDisplay.X - _dragStartDisplay.X);
        double height = Math.Abs(currentDisplay.Y - _dragStartDisplay.Y);

        Canvas.SetLeft(LiveRectPreview, left);
        Canvas.SetTop(LiveRectPreview, top);
        LiveRectPreview.Width = Math.Max(1, width);
        LiveRectPreview.Height = Math.Max(1, height);

        if (tool == AnnotationToolKind.Pixelate)
        {
            LiveRectPreview.BorderBrush = PixelateBorderBrush;
            LiveRectPreview.Background = PixelateFillBrush;
        }
        else if (tool == AnnotationToolKind.Highlighter)
        {
            var hlBrush = new SolidColorBrush(Color.FromArgb(100, color.R, color.G, color.B));
            hlBrush.Freeze();
            LiveRectPreview.BorderBrush = Brushes.Transparent;
            LiveRectPreview.Background = hlBrush;
        }
        else
        {
            var rectBrush = new SolidColorBrush(color);
            rectBrush.Freeze();
            LiveRectPreview.BorderBrush = rectBrush;
            LiveRectPreview.Background = Brushes.Transparent;
        }

        LiveRectPreview.Visibility = Visibility.Visible;
    }

    private void InlineTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            InlineTextPrompt.Visibility = Visibility.Collapsed;
            _pendingTextImagePoint = null;
            e.Handled = true;
            Focus();
        }
        else if (e.Key == Key.Enter)
        {
            string text = InlineTextBox.Text.Trim();
            InlineTextPrompt.Visibility = Visibility.Collapsed;

            if (!string.IsNullOrEmpty(text))
            {
                if (_editingTextAnnotationIndex.HasValue &&
                    _editingTextAnnotationIndex.Value >= 0 &&
                    _editingTextAnnotationIndex.Value < _annotations.Count)
                {
                    int editIdx = _editingTextAnnotationIndex.Value;
                    string oldText = _annotations[editIdx].Text ?? string.Empty;
                    if (!string.Equals(oldText, text, StringComparison.Ordinal))
                    {
                        _annotations[editIdx] = _annotations[editIdx] with { Text = text };
                        RecordAction(new EditTextAnnotationAction(editIdx, oldText, text));
                        RebuildCompositeAndExport();
                        ShowFeedback("Metin güncellendi ✓");
                    }
                }
                else if (_pendingTextImagePoint.HasValue)
                {
                    var txtAnn = new CaptureAnnotation(
                        AnnotationToolKind.Text,
                        _pendingTextImagePoint.Value,
                        _pendingTextImagePoint.Value,
                        GetActiveColor(),
                        Text: text);
                    _annotations.Add(txtAnn);
                    RecordAction(new AddAnnotationAction(txtAnn));
                    RebuildCompositeAndExport();
                }
            }

            _pendingTextImagePoint = null;
            _editingTextAnnotationIndex = null;
            e.Handled = true;
            Focus();
        }
    }

    private void DrawTool_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || ImageStageGrid is null)
        {
            return;
        }

        if (ToolMoveRadio.IsChecked == true)
        {
            ImageStageGrid.Cursor = Cursors.Arrow;
            UpdateSelectionOverlay();
        }
        else
        {
            _selectedAnnotationIndex = -1;
            ImageStageGrid.Cursor = Cursors.Cross;
            UpdateSelectionOverlay();
        }
    }

    private void PreviewImage_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateSelectionOverlay();

    private void UndoButton_Click(object sender, RoutedEventArgs e) => UndoLastAction();

    private void RedoButton_Click(object sender, RoutedEventArgs e) => RedoLastAction();

    private void ClearAnnotationsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_annotations.Count == 0)
        {
            return;
        }

        List<CaptureAnnotation> removed = [.. _annotations];
        _annotations.Clear();
        _selectedAnnotationIndex = -1;
        RecordAction(new ClearAnnotationsAction(removed));
        RebuildCompositeAndExport();
        ShowFeedback("Tüm çizimler temizlendi");
    }

    private void BeautifyCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || BeautifyThemesPanel is null)
        {
            return;
        }

        BeautifyThemesPanel.Visibility = BeautifyCheckBox.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;

        RebuildCompositeAndExport();
    }

    private void BeautifyTheme_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        RebuildCompositeAndExport();
    }

    private void ExportFormat_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || QualityPanel is null || ScalePanel is null)
        {
            return;
        }

        CaptureExportFormat format = GetSelectedExportFormat();
        QualityPanel.Visibility = format == CaptureExportFormat.Jpeg ? Visibility.Visible : Visibility.Collapsed;
        ScalePanel.Visibility = format == CaptureExportFormat.Ico ? Visibility.Collapsed : Visibility.Visible;

        RebuildCompositeAndExport();
    }

    private void QualitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || QualityValueText is null)
        {
            return;
        }

        QualityValueText.Text = $"{(int)Math.Round(e.NewValue)}%";
        ScheduleRebuild();
    }

    private void ScalePreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int pct))
        {
            _scalePercent = pct;
            RebuildCompositeAndExport();
        }
    }

    private void CopyImageButton_Click(object sender, RoutedEventArgs e) => CopyConvertedImage();

    private void SaveButton_Click(object sender, RoutedEventArgs e) => SaveConvertedImage();

    private void CopyBase64Button_Click(object sender, RoutedEventArgs e)
    {
        if (_exportBytes is null)
        {
            return;
        }

        string dataUri = ScreenCaptureService.ToDataUri(_exportBytes, GetSelectedExportFormat());
        if (_host.CopyText(dataUri))
        {
            ShowFeedback($"Base64 kopyalandı ({dataUri.Length:N0} karakter) ✓");
        }
    }

    private void UserControl_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void UserControl_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0)
        {
            TryLoadFromFile(files[0]);
        }
    }
}

