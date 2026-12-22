using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using Shortcut.Core;
using Shortcut.UI;

namespace Shortcut.Tools.HtmlViewer;

public partial class HtmlViewerView : UserControl
{
    // Safely under WebView2's 2MB NavigateToString byte limit even for multi-byte UTF-8 text.
    private const int MaxNavigateToStringChars = 500_000;

    private const string EmptyPreviewHtml = """
        <!DOCTYPE html>
        <html lang="tr">
        <head>
          <meta charset="utf-8">
          <style>
            html, body {
              margin: 0;
              padding: 0;
              height: 100%;
              background: #1B1F2A;
              color: #6B7280;
              font-family: 'Segoe UI', system-ui, sans-serif;
              display: flex;
              align-items: center;
              justify-content: center;
              text-align: center;
              user-select: none;
            }
            .box {
              max-width: 300px;
              padding: 20px;
            }
            .title {
              color: #9CA3AF;
              font-size: 14px;
              font-weight: 600;
              margin-bottom: 6px;
            }
            .desc {
              font-size: 12px;
              line-height: 1.5;
            }
          </style>
        </head>
        <body>
          <div class="box">
            <div class="title">Canlı Tarayıcı Önizleme</div>
            <div class="desc">Sol tarafa HTML kodu yapıştırdığınızda tarayıcı çıktısı burada anlık olarak görünür.</div>
          </div>
        </body>
        </html>
        """;

    private static readonly SolidColorBrush ReadyDotBrush = CreateFrozenBrush(107, 114, 128);
    private static readonly SolidColorBrush ValidDotBrush = CreateFrozenBrush(34, 197, 94);
    private static readonly SolidColorBrush WarningDotBrush = CreateFrozenBrush(245, 158, 11);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private readonly IToolHost _host;
    private readonly DispatcherTimer _updateDebounceTimer;
    private readonly DispatcherTimer _feedbackTimer;

    private IReadOnlyList<HtmlTreeNode> _currentRoots = [];
    private bool _suppressTextChanged;
    private bool _webViewInitializing;
    private bool _webViewReady;
    private bool _webViewSuspended;
    private string? _tempPreviewFilePath;
    private string? _currentFilePath;
    private string? _lastFetchedUrl;
    private string? _clipboardAutoUrl;
    private int? _firstWarningLine;

    public HtmlViewerView(IToolHost host)
    {
        _host = host;
        InitializeComponent();
        CodeEditorNavigation.EnableCtrlWheelZoom(HtmlEditorTextBox, EditorLineGutter);
        PreviewWebView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 27, 31, 42);

        _updateDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _updateDebounceTimer.Tick += (_, _) =>
        {
            _updateDebounceTimer.Stop();
            RefreshOutput();
        };

        _feedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _feedbackTimer.Tick += (_, _) =>
        {
            _feedbackTimer.Stop();
            FeedbackText.Text = string.Empty;
        };

        if (Application.Current is not null)
        {
            Application.Current.Exit += (_, _) => CleanupWebViewAndTempFile();
        }
    }

    private void CleanupWebViewAndTempFile()
    {
        _updateDebounceTimer.Stop();
        _feedbackTimer.Stop();

        try
        {
            if (PreviewWebView.CoreWebView2 is not null)
            {
                PreviewWebView.CoreWebView2.NewWindowRequested -= CoreWebView2_NewWindowRequested;
            }

            PreviewWebView.Dispose();
        }
        catch
        {
            // Ignore disposal errors during shutdown.
        }

        if (!string.IsNullOrEmpty(_tempPreviewFilePath))
        {
            try
            {
                if (File.Exists(_tempPreviewFilePath))
                {
                    File.Delete(_tempPreviewFilePath);
                }
            }
            catch
            {
                // Ignore temp file cleanup errors.
            }
        }
    }

    public void OnShown()
    {
        CheckClipboardForAutoPaste();
        if (_webViewSuspended && _webViewReady)
        {
            _webViewSuspended = false;
            RenderPreview(HtmlEditorTextBox.Text);
        }

        Dispatcher.BeginInvoke(() => HtmlEditorTextBox.Focus());
    }

    public async void OnHidden()
    {
        if (!_webViewReady || _webViewSuspended || PreviewWebView.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            bool suspended = await PreviewWebView.CoreWebView2.TrySuspendAsync();
            if (suspended)
            {
                _webViewSuspended = true;
            }
        }
        catch
        {
            // Ignore suspend errors if WebView2 is navigating or shutting down.
        }
    }

    private void CheckClipboardForAutoPaste()
    {
        if (!string.IsNullOrWhiteSpace(HtmlEditorTextBox.Text))
        {
            AutoPasteButton.Visibility = Visibility.Collapsed;
            _clipboardAutoUrl = null;
            return;
        }

        try
        {
            if (Clipboard.ContainsText())
            {
                string clip = Clipboard.GetText();
                if (DataFormatConverter.LooksLikeHtml(clip))
                {
                    _clipboardAutoUrl = null;
                    AutoPasteButton.Content = "📋 Panodan HTML Yapıştır";
                    AutoPasteButton.ToolTip = "Panoda algılanan HTML kodunu editöre yapıştır";
                    AutoPasteButton.Visibility = Visibility.Visible;
                    return;
                }

                if (UrlContentFetcher.LooksLikeHttpUrl(clip))
                {
                    _clipboardAutoUrl = clip.Trim();
                    AutoPasteButton.Content = "🌐 Panodaki URL'den Getir";
                    AutoPasteButton.ToolTip = _clipboardAutoUrl;
                    AutoPasteButton.Visibility = Visibility.Visible;
                    return;
                }
            }
        }
        catch
        {
            // Ignore clipboard errors.
        }

        _clipboardAutoUrl = null;
        AutoPasteButton.Visibility = Visibility.Collapsed;
    }

    private void AutoPasteButton_Click(object sender, RoutedEventArgs e)
    {
        AutoPasteButton.Visibility = Visibility.Collapsed;
        if (!string.IsNullOrEmpty(_clipboardAutoUrl))
        {
            string url = _clipboardAutoUrl;
            _clipboardAutoUrl = null;
            _ = UrlBar.FetchUrlAsync(url);
            return;
        }

        try
        {
            if (Clipboard.ContainsText())
            {
                _lastFetchedUrl = null;
                UrlBar.ResetSourceUrl();
                SetEditorText(Clipboard.GetText());
                RefreshOutput();
                ShowFeedback("Panodaki HTML yapıştırıldı ✓");
            }
        }
        catch (Exception ex)
        {
            ShowFeedback($"Pano okunamadı: {ex.Message}");
        }
    }

    private void OpenUrlButton_Click(object sender, RoutedEventArgs e) =>
        UrlBar.ToggleOpen();

    private void UrlBar_ContentFetched(UrlFetchResult result)
    {
        _currentFilePath = null;
        _clipboardAutoUrl = null;
        _lastFetchedUrl = result.FinalUrl;
        SetEditorText(result.Content);
        RefreshOutput();
        string sizeLabel = result.BytesReceived >= 1024
            ? $"{result.BytesReceived / 1024.0:F1} KB"
            : $"{result.BytesReceived} B";
        ShowFeedback($"URL'den yüklendi ({sizeLabel}) ✓");
        Dispatcher.BeginInvoke(() => HtmlEditorTextBox.Focus());
    }

    private void UrlBar_Closed() =>
        Dispatcher.BeginInvoke(() => HtmlEditorTextBox.Focus());

    private void ViewportPreset_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || ViewportFrameBorder is null)
        {
            return;
        }

        if (ViewportMobileRadio.IsChecked == true)
        {
            ViewportFrameBorder.HorizontalAlignment = HorizontalAlignment.Center;
            ViewportFrameBorder.Width = 375;
            ViewportFrameBorder.BorderThickness = new Thickness(1, 0, 1, 0);
        }
        else if (ViewportTabletRadio.IsChecked == true)
        {
            ViewportFrameBorder.HorizontalAlignment = HorizontalAlignment.Center;
            ViewportFrameBorder.Width = 768;
            ViewportFrameBorder.BorderThickness = new Thickness(1, 0, 1, 0);
        }
        else
        {
            ViewportFrameBorder.HorizontalAlignment = HorizontalAlignment.Stretch;
            ViewportFrameBorder.Width = double.NaN;
            ViewportFrameBorder.BorderThickness = new Thickness(0);
        }
    }

    public bool HandleKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F && DomTabRadio.IsChecked == true)
        {
            if (RightPane.Visibility != Visibility.Visible)
            {
                SplitViewRadio.IsChecked = true;
            }

            SearchTextBox.Focus();
            SearchTextBox.SelectAll();
            return true;
        }

        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.F)
        {
            FormatCurrentHtml();
            return true;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S)
        {
            SaveCurrentFile();
            return true;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.L)
        {
            UrlBar.OpenAndFocus();
            return true;
        }

        return false;
    }

    private void SaveFileButton_Click(object sender, RoutedEventArgs e) => SaveCurrentFile();

    private void SaveCurrentFile()
    {
        string text = HtmlEditorTextBox.Text;
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "HTML Dosyasını Kaydet",
            Filter = "HTML Dosyası (*.html;*.htm)|*.html;*.htm|Tüm Dosyalar (*.*)|*.*",
            FileName = string.IsNullOrEmpty(_currentFilePath) ? "sayfa.html" : Path.GetFileName(_currentFilePath),
            InitialDirectory = string.IsNullOrEmpty(_currentFilePath) ? string.Empty : Path.GetDirectoryName(_currentFilePath) ?? string.Empty
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                File.WriteAllText(dialog.FileName, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                _currentFilePath = dialog.FileName;
                ShowFeedback($"Kaydedildi: {Path.GetFileName(dialog.FileName)} ✓");
            }
            catch (Exception ex)
            {
                ShowFeedback($"Kaydetme hatası: {ex.Message}");
            }
        }
    }

    private void WordWrapToggle_Click(object sender, RoutedEventArgs e)
    {
        bool wrap = WordWrapToggle.IsChecked == true;
        HtmlEditorTextBox.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        HtmlEditorTextBox.HorizontalScrollBarVisibility = wrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        Dispatcher.BeginInvoke(() => EditorLineGutter.Refresh(), DispatcherPriority.Render);
    }

    private void WarningBanner_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_firstWarningLine.HasValue)
        {
            return;
        }

        if (EditorPane.Visibility != Visibility.Visible)
        {
            SplitViewRadio.IsChecked = true;
        }

        Dispatcher.BeginInvoke(() => CodeEditorNavigation.JumpToLineColumn(HtmlEditorTextBox, _firstWarningLine.Value));
    }

    private async void CapturePreviewImageButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_webViewReady || PreviewWebView.CoreWebView2 is null)
        {
            ShowFeedback("Önizleme henüz hazır değil.");
            return;
        }

        try
        {
            using var ms = new MemoryStream();
            await PreviewWebView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();

            Clipboard.SetImage(bmp);
            ShowFeedback("Önizleme görseli panoya kopyalandı ✓");
        }
        catch (Exception ex)
        {
            ShowFeedback($"Görsel kopyalanamadı: {ex.Message}");
        }
    }

    private async void UserControl_Loaded(object sender, RoutedEventArgs e)
    {
        await EnsureWebViewInitializedAsync();
    }

    private async Task EnsureWebViewInitializedAsync()
    {
        if (_webViewReady || _webViewInitializing)
        {
            return;
        }

        _webViewInitializing = true;
        try
        {
            string userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Shortcut",
                "WebView2");

            Directory.CreateDirectory(userDataFolder);

            CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: userDataFolder);

            await PreviewWebView.EnsureCoreWebView2Async(environment);

            if (Dispatcher.HasShutdownStarted || PreviewWebView.CoreWebView2 is null)
            {
                return;
            }

            PreviewWebView.CoreWebView2.Settings.AreDevToolsEnabled = true;
            PreviewWebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            PreviewWebView.CoreWebView2.NewWindowRequested += CoreWebView2_NewWindowRequested;

            _webViewReady = true;
            WebViewStatusText.Visibility = Visibility.Collapsed;
            PreviewWebView.Visibility = Visibility.Visible;
            RenderPreview(HtmlEditorTextBox.Text);
        }
        catch (Exception ex)
        {
            PreviewWebView.Visibility = Visibility.Collapsed;
            WebViewStatusText.Text =
                $"WebView2 önizleme başlatılamadı.{Environment.NewLine}{ex.Message}{Environment.NewLine}DOM sekmesini kullanabilir veya 'Tarayıcıda Aç' ile görüntüleyebilirsiniz.";
            WebViewStatusText.Visibility = Visibility.Visible;
        }
        finally
        {
            _webViewInitializing = false;
        }
    }

    private void CoreWebView2_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (Uri.TryCreate(e.Uri, UriKind.Absolute, out Uri? uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            e.Handled = true;
            TryOpenExternalUrl(uri.AbsoluteUri);
        }
    }

    private void RefreshOutput()
    {
        string raw = HtmlEditorTextBox.Text;
        UpdateParsedState(raw);
        RenderPreview(raw);
    }

    private void UpdateParsedState(string raw)
    {
        if (UrlContentFetcher.LooksLikeHttpUrl(raw))
        {
            _currentRoots = [];
            _firstWarningLine = null;
            EditorLineGutter.ErrorLine = null;
            HtmlTreeView.ItemsSource = null;
            TreeEmptyHint.Visibility = Visibility.Visible;
            WarningBanner.Visibility = Visibility.Collapsed;
            SelectedSelectorButton.Visibility = Visibility.Collapsed;
            SearchMatchText.Visibility = Visibility.Collapsed;
            StatusDot.Fill = ReadyDotBrush;
            StatusSummaryText.Text = "URL algılandı — Getir ile yükleyebilirsiniz";
            UrlBar.OfferDetectedUrl(raw);
            return;
        }

        UrlBar.DismissDetectedUrlHint();
        HtmlParseResult result = HtmlViewerService.Parse(raw);

        if (result.IsEmpty)
        {
            _currentRoots = [];
            _firstWarningLine = null;
            EditorLineGutter.ErrorLine = null;
            HtmlTreeView.ItemsSource = null;
            TreeEmptyHint.Visibility = Visibility.Visible;
            WarningBanner.Visibility = Visibility.Collapsed;
            SelectedSelectorButton.Visibility = Visibility.Collapsed;
            SearchMatchText.Visibility = Visibility.Collapsed;
            StatusDot.Fill = ReadyDotBrush;
            StatusSummaryText.Text = "Hazır";
            return;
        }

        _currentRoots = result.RootNodes;
        HtmlTreeView.ItemsSource = _currentRoots;
        TreeEmptyHint.Visibility = _currentRoots.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (result.Warnings.Count > 0)
        {
            _firstWarningLine = result.FirstWarningLine;
            EditorLineGutter.ErrorLine = _firstWarningLine;
            string linePrefix = _firstWarningLine.HasValue ? $"Satır {_firstWarningLine.Value} — " : string.Empty;
            string summary = result.Warnings.Count == 1
                ? $"{linePrefix}{result.Warnings[0]}"
                : $"{linePrefix}{result.Warnings[0]} (+{result.Warnings.Count - 1} uyarı daha)";

            WarningBannerText.Text = summary;
            WarningBanner.Visibility = Visibility.Visible;
            StatusDot.Fill = WarningDotBrush;
            StatusSummaryText.Text = $"{result.ElementCount} etiket  •  {result.AttributeCount} öznitelik  •  {result.Warnings.Count} uyarı";
        }
        else
        {
            _firstWarningLine = null;
            EditorLineGutter.ErrorLine = null;
            WarningBanner.Visibility = Visibility.Collapsed;
            StatusDot.Fill = ValidDotBrush;
            StatusSummaryText.Text = $"Geçerli HTML  •  {result.ElementCount} etiket  •  {result.AttributeCount} öznitelik";
        }

        ApplySearchFilter();
    }

    private void RenderPreview(string? rawHtml)
    {
        if (!_webViewReady || PreviewWebView.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            if (string.IsNullOrWhiteSpace(rawHtml))
            {
                PreviewWebView.NavigateToString(EmptyPreviewHtml);
                return;
            }

            string htmlToRender = !string.IsNullOrEmpty(_lastFetchedUrl)
                ? UrlContentFetcher.InjectHtmlBaseHref(rawHtml, _lastFetchedUrl)
                : rawHtml;

            if (htmlToRender.Length <= MaxNavigateToStringChars)
            {
                try
                {
                    PreviewWebView.NavigateToString(htmlToRender);
                    return;
                }
                catch (ArgumentException)
                {
                    // Fall through to temp file if UTF-8 byte length still exceeded WebView2's limit.
                }
            }

            // WebView2 NavigateToString has a ~2MB limit; fall back to a temp file for huge HTML documents.
            string tempPath = WriteTempPreviewFile(htmlToRender);
            PreviewWebView.CoreWebView2.Navigate(new Uri(tempPath).AbsoluteUri);
        }
        catch (Exception ex)
        {
            ShowFeedback($"Önizleme hatası: {ex.Message}");
        }
    }

    private string WriteTempPreviewFile(string html)
    {
        _tempPreviewFilePath ??= Path.Combine(Path.GetTempPath(), $"shortcut-html-preview-{Environment.ProcessId}.html");
        File.WriteAllText(_tempPreviewFilePath, html);
        return _tempPreviewFilePath;
    }

    private void ApplySearchFilter()
    {
        string query = SearchTextBox.Text;
        if (_currentRoots.Count == 0 || string.IsNullOrWhiteSpace(query))
        {
            HtmlViewerService.ApplySearch(_currentRoots, string.Empty);
            SearchMatchText.Visibility = Visibility.Collapsed;
            return;
        }

        int matches = HtmlViewerService.ApplySearch(_currentRoots, query);
        SearchMatchText.Text = matches == 0 ? "Eşleşme yok" : $"{matches} eşleşme";
        SearchMatchText.Visibility = Visibility.Visible;
    }

    private void FormatCurrentHtml()
    {
        string raw = HtmlEditorTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        try
        {
            string formatted = HtmlViewerService.FormatPretty(raw);
            SetEditorText(formatted);
            RefreshOutput();
            ShowFeedback("Biçimlendirildi ✓");
        }
        catch (Exception ex)
        {
            ShowFeedback($"Biçimlendirme hatası: {ex.Message}");
        }
    }

    private void MinifyCurrentHtml()
    {
        string raw = HtmlEditorTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        try
        {
            string minified = HtmlViewerService.Minify(raw);
            SetEditorText(minified);
            RefreshOutput();
            ShowFeedback("Sıkıştırıldı ✓");
        }
        catch (Exception ex)
        {
            ShowFeedback($"Sıkıştırma hatası: {ex.Message}");
        }
    }

    private void SetEditorText(string text)
    {
        _updateDebounceTimer.Stop();
        _suppressTextChanged = true;
        try
        {
            HtmlEditorTextBox.Text = text;
            EditorPlaceholder.Visibility = string.IsNullOrEmpty(text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        finally
        {
            _suppressTextChanged = false;
        }
    }

    private void LoadFromFile(string filePath)
    {
        _updateDebounceTimer.Stop();
        try
        {
            string content = SafeFileLoader.ReadTextSafe(filePath);
            _currentFilePath = filePath;
            _lastFetchedUrl = null;
            UrlBar.ResetSourceUrl();
            SetEditorText(content);
            RefreshOutput();
            ShowFeedback($"Yüklendi: {Path.GetFileName(filePath)}");
        }
        catch (Exception ex)
        {
            WarningBannerText.Text = $"Dosya okunamadı: {ex.Message}";
            WarningBanner.Visibility = Visibility.Visible;
            StatusDot.Fill = WarningDotBrush;
            StatusSummaryText.Text = "Dosya hatası";
        }
    }

    private void ShowFeedback(string message)
    {
        FeedbackText.Text = message;
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private static void TryOpenExternalUrl(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell open errors
        }
    }

    private HtmlTreeNode? GetSelectedNode() => HtmlTreeView.SelectedItem as HtmlTreeNode;

    private void HtmlEditorTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        bool isEmpty = string.IsNullOrEmpty(HtmlEditorTextBox.Text);
        EditorPlaceholder.Visibility = isEmpty
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (!isEmpty)
        {
            AutoPasteButton.Visibility = Visibility.Collapsed;
        }

        if (_suppressTextChanged)
        {
            return;
        }

        _updateDebounceTimer.Stop();
        _updateDebounceTimer.Start();
    }

    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchTextBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        ApplySearchFilter();
    }

    private void FormatButton_Click(object sender, RoutedEventArgs e) => FormatCurrentHtml();

    private void MinifyButton_Click(object sender, RoutedEventArgs e) => MinifyCurrentHtml();

    private void CopyHtmlButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(HtmlEditorTextBox.Text))
        {
            return;
        }

        if (_host.CopyText(HtmlEditorTextBox.Text))
        {
            ShowFeedback("HTML panoya kopyalandı ✓");
        }
    }

    private void SendToDiffButton_Click(object sender, RoutedEventArgs e)
    {
        string raw = HtmlEditorTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        ToolBridge.SendToTextDiff(raw, "HTML Görüntüleyici");
        ShowFeedback("Metin Karşılaştırma'ya gönderildi ✓");
    }

    private void OpenFileButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "HTML Dosyası Aç",
            Filter = "HTML Dosyaları (*.html;*.htm;*.cshtml;*.razor;*.svg)|*.html;*.htm;*.cshtml;*.razor;*.svg|Tüm Dosyalar (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            LoadFromFile(dialog.FileName);
        }
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        _lastFetchedUrl = null;
        UrlBar.ResetSourceUrl();
        SetEditorText(string.Empty);
        SearchTextBox.Text = string.Empty;
        RefreshOutput();
        HtmlEditorTextBox.Focus();
    }

    private async void RefreshPreviewButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_webViewReady)
        {
            await EnsureWebViewInitializedAsync();
            return;
        }

        RenderPreview(HtmlEditorTextBox.Text);
        ShowFeedback("Önizleme yenilendi");
    }

    private void OpenInBrowserButton_Click(object sender, RoutedEventArgs e)
    {
        string raw = HtmlEditorTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        try
        {
            string htmlToOpen = !string.IsNullOrEmpty(_lastFetchedUrl)
                ? UrlContentFetcher.InjectHtmlBaseHref(raw, _lastFetchedUrl)
                : raw;
            string tempPath = WriteTempPreviewFile(htmlToOpen);
            TryOpenExternalUrl(tempPath);
            ShowFeedback("Varsayılan tarayıcıda açıldı");
        }
        catch (Exception ex)
        {
            ShowFeedback($"Tarayıcıda açılamadı: {ex.Message}");
        }
    }

    private void LayoutMode_Changed(object sender, RoutedEventArgs e)
    {
        if (EditorColumn is null || RightColumn is null || SplitterColumn is null)
        {
            return;
        }

        if (SplitViewRadio.IsChecked == true)
        {
            EditorPane.Visibility = Visibility.Visible;
            MainSplitter.Visibility = Visibility.Visible;
            RightPane.Visibility = Visibility.Visible;
            EditorColumn.Width = new GridLength(1, GridUnitType.Star);
            EditorColumn.MinWidth = 180;
            SplitterColumn.Width = new GridLength(10);
            RightColumn.Width = new GridLength(1, GridUnitType.Star);
            RightColumn.MinWidth = 220;
        }
        else if (CodeOnlyRadio.IsChecked == true)
        {
            EditorPane.Visibility = Visibility.Visible;
            MainSplitter.Visibility = Visibility.Collapsed;
            RightPane.Visibility = Visibility.Collapsed;
            EditorColumn.Width = new GridLength(1, GridUnitType.Star);
            EditorColumn.MinWidth = 180;
            SplitterColumn.Width = new GridLength(0);
            RightColumn.MinWidth = 0;
            RightColumn.Width = new GridLength(0);
        }
        else if (PreviewOnlyRadio.IsChecked == true)
        {
            EditorPane.Visibility = Visibility.Collapsed;
            MainSplitter.Visibility = Visibility.Collapsed;
            RightPane.Visibility = Visibility.Visible;
            EditorColumn.MinWidth = 0;
            EditorColumn.Width = new GridLength(0);
            SplitterColumn.Width = new GridLength(0);
            RightColumn.Width = new GridLength(1, GridUnitType.Star);
            RightColumn.MinWidth = 220;
        }
    }

    private void RightPaneTab_Changed(object sender, RoutedEventArgs e)
    {
        if (BrowserPreviewHost is null || DomTreeHost is null)
        {
            return;
        }

        bool showBrowser = BrowserTabRadio.IsChecked == true;
        BrowserPreviewHost.Visibility = showBrowser ? Visibility.Visible : Visibility.Collapsed;
        PreviewToolbarPanel.Visibility = showBrowser ? Visibility.Visible : Visibility.Collapsed;

        DomTreeHost.Visibility = showBrowser ? Visibility.Collapsed : Visibility.Visible;
        DomToolbarPanel.Visibility = showBrowser ? Visibility.Collapsed : Visibility.Visible;

        if (showBrowser)
        {
            SelectedSelectorButton.Visibility = Visibility.Collapsed;
        }
        else if (GetSelectedNode() is { CssSelector.Length: > 0 } selected)
        {
            SelectedSelectorText.Text = selected.CssSelector;
            SelectedSelectorButton.Visibility = Visibility.Visible;
        }
    }

    private void ExpandAllButton_Click(object sender, RoutedEventArgs e) =>
        HtmlViewerService.SetExpandedRecursive(_currentRoots, true);

    private void CollapseAllButton_Click(object sender, RoutedEventArgs e)
    {
        HtmlViewerService.SetExpandedRecursive(_currentRoots, false);
        foreach (HtmlTreeNode root in _currentRoots)
        {
            if (root.HasChildren)
            {
                root.IsExpanded = true;
            }
        }
    }

    private void HtmlTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DomTabRadio.IsChecked == true &&
            e.NewValue is HtmlTreeNode node &&
            !string.IsNullOrEmpty(node.CssSelector))
        {
            SelectedSelectorText.Text = node.CssSelector;
            SelectedSelectorButton.Visibility = Visibility.Visible;
        }
        else
        {
            SelectedSelectorButton.Visibility = Visibility.Collapsed;
        }
    }

    private void TreeViewItem_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is TreeViewItem item &&
            ReferenceEquals(FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject), item))
        {
            item.IsSelected = true;
            item.Focus();
        }
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private void CopyNodeValue_Click(object sender, RoutedEventArgs e)
    {
        HtmlTreeNode? node = GetSelectedNode();
        if (node is not null && _host.CopyText(node.CopyableValue))
        {
            ShowFeedback("Değer kopyalandı ✓");
        }
    }

    private void CopyNodeSelector_Click(object sender, RoutedEventArgs e)
    {
        HtmlTreeNode? node = GetSelectedNode();
        if (node is not null && !string.IsNullOrEmpty(node.CssSelector) && _host.CopyText(node.CssSelector))
        {
            ShowFeedback("CSS seçici kopyalandı ✓");
        }
    }

    private void CopyNodeHtml_Click(object sender, RoutedEventArgs e)
    {
        HtmlTreeNode? node = GetSelectedNode();
        if (node is not null && _host.CopyText(node.RawHtml))
        {
            ShowFeedback("Alt HTML kopyalandı ✓");
        }
    }

    private void ExpandBranch_Click(object sender, RoutedEventArgs e) =>
        HtmlViewerService.SetExpandedRecursive(GetSelectedNode(), true);

    private void CollapseBranch_Click(object sender, RoutedEventArgs e) =>
        HtmlViewerService.SetExpandedRecursive(GetSelectedNode(), false);

    private void SelectedSelectorButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(SelectedSelectorText.Text) && _host.CopyText(SelectedSelectorText.Text))
        {
            ShowFeedback("CSS seçici kopyalandı ✓");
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
            LoadFromFile(files[0]);
        }
    }
}
