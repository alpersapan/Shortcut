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
    private readonly IToolHost _host;
    private readonly List<CaptureAnnotation> _annotations = [];
    private readonly DispatcherTimer _exportDebounceTimer;
    private readonly DispatcherTimer _feedbackTimer;

    private CapturedImageInfo? _baseImage;
    private Drawing.Bitmap? _compositeBitmap;
    private byte[]? _exportBytes;
    private BitmapSource? _exportPreview;

    private int _scalePercent = 100;
    private bool _isCapturing;
    private bool _isDrawing;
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

    private void CancelInlineTextPrompt()
    {
        InlineTextPrompt.Visibility = Visibility.Collapsed;
        _pendingTextImagePoint = null;
    }

    private void CancelLiveDrawing()
    {
        _isDrawing = false;
        LiveRectPreview.Visibility = Visibility.Collapsed;
        LiveArrowPreview.Visibility = Visibility.Collapsed;
    }

    private void DisposeBitmaps()
    {
        _exportDebounceTimer.Stop();
        _feedbackTimer.Stop();
        _compositeBitmap?.Dispose();
        _compositeBitmap = null;
        _baseImage?.Bitmap.Dispose();
        _baseImage = null;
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

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.V && e.OriginalSource is not TextBox)
        {
            TryPasteFromClipboard();
            return true;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z && e.OriginalSource is not TextBox)
        {
            UndoLastAnnotation();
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
        _baseImage?.Bitmap.Dispose();
        _baseImage = info;
        _annotations.Clear();
        _scalePercent = 100;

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
        }
        catch (Exception ex)
        {
            ShowFeedback($"İşleme hatası: {ex.Message}");
        }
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
        bool hasAny = _annotations.Count > 0;
        UndoButton.IsEnabled = hasAny;
        ClearAnnotationsButton.IsEnabled = hasAny;
    }

    private void UndoLastAnnotation()
    {
        if (_annotations.Count == 0)
        {
            return;
        }

        _annotations.RemoveAt(_annotations.Count - 1);
        UpdateAnnotationActionButtons();
        RebuildCompositeAndExport();
        ShowFeedback("Son çizim geri alındı");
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

        AnnotationToolKind activeTool = GetActiveTool();

        if (activeTool == AnnotationToolKind.StepBadge)
        {
            int nextStep = _annotations.Count(a => a.Kind == AnnotationToolKind.StepBadge) + 1;
            _annotations.Add(new CaptureAnnotation(
                AnnotationToolKind.StepBadge,
                imgPt,
                imgPt,
                GetActiveColor(),
                StepNumber: nextStep));
            UpdateAnnotationActionButtons();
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

        _isDrawing = true;
        _dragStartDisplay = displayPt;
        _dragStartImage = imgPt;
        ImageStageGrid.CaptureMouse();
        UpdateLiveDrawingPreview(displayPt, activeTool);
    }

    private void ImageStage_MouseMove(object sender, MouseEventArgs e)
    {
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

        AnnotationToolKind tool = GetActiveTool();
        float stroke = _baseImage is not null
            ? Math.Clamp(Math.Min(_baseImage.Bitmap.Width, _baseImage.Bitmap.Height) * 0.005f, 3f, 7f)
            : 4f;

        _annotations.Add(new CaptureAnnotation(
            tool,
            _dragStartImage,
            endImg,
            GetActiveColor(),
            StrokeWidth: stroke));

        UpdateAnnotationActionButtons();
        RebuildCompositeAndExport();
    }

    private void UpdateLiveDrawingPreview(Point currentDisplay, AnnotationToolKind tool)
    {
        Color color = GetActiveWpfColor();

        if (tool == AnnotationToolKind.Arrow)
        {
            LiveRectPreview.Visibility = Visibility.Collapsed;
            LiveArrowPreview.Stroke = new SolidColorBrush(color);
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
            LiveRectPreview.BorderBrush = new SolidColorBrush(Color.FromRgb(167, 139, 250));
            LiveRectPreview.Background = new SolidColorBrush(Color.FromArgb(65, 124, 92, 252));
        }
        else if (tool == AnnotationToolKind.Highlighter)
        {
            LiveRectPreview.BorderBrush = Brushes.Transparent;
            LiveRectPreview.Background = new SolidColorBrush(Color.FromArgb(100, color.R, color.G, color.B));
        }
        else
        {
            LiveRectPreview.BorderBrush = new SolidColorBrush(color);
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

            if (!string.IsNullOrEmpty(text) && _pendingTextImagePoint.HasValue)
            {
                _annotations.Add(new CaptureAnnotation(
                    AnnotationToolKind.Text,
                    _pendingTextImagePoint.Value,
                    _pendingTextImagePoint.Value,
                    GetActiveColor(),
                    Text: text));
                UpdateAnnotationActionButtons();
                RebuildCompositeAndExport();
            }

            _pendingTextImagePoint = null;
            e.Handled = true;
            Focus();
        }
    }

    private void UndoButton_Click(object sender, RoutedEventArgs e) => UndoLastAnnotation();

    private void ClearAnnotationsButton_Click(object sender, RoutedEventArgs e)
    {
        _annotations.Clear();
        UpdateAnnotationActionButtons();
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

