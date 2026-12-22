using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Shortcut.Core;
using Shortcut.UI;

namespace Shortcut.Tools.JsonViewer;

public partial class JsonViewerView : UserControl
{
    private static readonly SolidColorBrush ReadyDotBrush = CreateFrozenBrush(107, 114, 128);
    private static readonly SolidColorBrush ValidDotBrush = CreateFrozenBrush(34, 197, 94);
    private static readonly SolidColorBrush ErrorDotBrush = CreateFrozenBrush(239, 68, 68);
    private static readonly SolidColorBrush FeedbackOkBrush = CreateFrozenBrush(74, 222, 128);
    private static readonly SolidColorBrush FeedbackErrBrush = CreateFrozenBrush(252, 165, 165);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private readonly IToolHost _host;
    private readonly DispatcherTimer _parseDebounceTimer;
    private readonly DispatcherTimer _feedbackTimer;

    private const int AsyncParseThresholdChars = 65_536;

    private JsonTreeNode? _currentRoot;
    private bool _suppressTextChanged;
    private string? _currentFilePath;
    private string? _clipboardAutoUrl;
    private int? _lastErrorLine;
    private int _lastErrorColumn = 1;
    private long _parseGeneration;

    public JsonViewerView(IToolHost host)
    {
        _host = host;
        InitializeComponent();
        CodeEditorNavigation.EnableCtrlWheelZoom(JsonEditorTextBox, EditorLineGutter);

        _parseDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _parseDebounceTimer.Tick += (_, _) =>
        {
            _parseDebounceTimer.Stop();
            ParseCurrentText();
        };

        _feedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _feedbackTimer.Tick += (_, _) =>
        {
            _feedbackTimer.Stop();
            FeedbackText.Text = string.Empty;
        };
    }

    public void OnShown()
    {
        CheckClipboardForAutoPaste();
        Dispatcher.BeginInvoke(() => JsonEditorTextBox.Focus());
    }

    private void CheckClipboardForAutoPaste()
    {
        if (!string.IsNullOrWhiteSpace(JsonEditorTextBox.Text))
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
                if (DataFormatConverter.LooksLikeValidJson(clip))
                {
                    _clipboardAutoUrl = null;
                    AutoPasteButton.Content = "📋 Panodan JSON Yapıştır";
                    AutoPasteButton.ToolTip = "Panoda algılanan geçerli JSON'u yapıştır";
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
                SetEditorText(Clipboard.GetText());
                ParseCurrentText();
                ShowFeedback("Panodaki JSON yapıştırıldı ✓");
            }
        }
        catch (Exception ex)
        {
            ShowFeedback($"Pano okunamadı: {ex.Message}", isError: true);
        }
    }

    private void OpenUrlButton_Click(object sender, RoutedEventArgs e) =>
        UrlBar.ToggleOpen();

    private void UrlBar_ContentFetched(UrlFetchResult result)
    {
        _currentFilePath = null;
        _clipboardAutoUrl = null;
        SetEditorText(result.Content);
        ParseCurrentText();
        string sizeLabel = result.BytesReceived >= 1024
            ? $"{result.BytesReceived / 1024.0:F1} KB"
            : $"{result.BytesReceived} B";
        ShowFeedback($"URL'den yüklendi ({sizeLabel}) ✓");
        Dispatcher.BeginInvoke(() => JsonEditorTextBox.Focus());
    }

    private void UrlBar_Closed() =>
        Dispatcher.BeginInvoke(() => JsonEditorTextBox.Focus());

    private void ConvertToXmlButton_Click(object sender, RoutedEventArgs e)
    {
        string raw = JsonEditorTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        try
        {
            string xml = DataFormatConverter.JsonToXml(raw);
            if (_host.CopyText(xml))
            {
                ShowFeedback("XML olarak panoya kopyalandı ✓");
            }
        }
        catch (Exception ex)
        {
            ShowFeedback($"XML dönüşüm hatası: {ex.Message}");
        }
    }

    private void ConvertToCSharpButton_Click(object sender, RoutedEventArgs e)
    {
        string raw = JsonEditorTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        try
        {
            string csharp = DataFormatConverter.JsonToCSharpModels(raw);
            if (_host.CopyText(csharp))
            {
                ShowFeedback("C# sınıfları panoya kopyalandı ✓");
            }
        }
        catch (Exception ex)
        {
            ShowFeedback($"C# üretim hatası: {ex.Message}");
        }
    }

    private void SortKeysButton_Click(object sender, RoutedEventArgs e)
    {
        string raw = JsonEditorTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        try
        {
            string sorted = DataFormatConverter.SortJsonKeys(raw);
            SetEditorText(sorted);
            ParseCurrentText();
            ShowFeedback("Anahtarlar A→Z sıralandı ✓");
        }
        catch
        {
            ParseCurrentText();
        }
    }

    private void UnescapeButton_Click(object sender, RoutedEventArgs e)
    {
        string raw = JsonEditorTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        try
        {
            string unescaped = DataFormatConverter.UnescapeJson(raw);
            SetEditorText(unescaped);
            ParseCurrentText();
            ShowFeedback("Kaçışlı JSON çözüldü ✓");
        }
        catch (Exception ex)
        {
            ShowFeedback($"Unescape hatası: {ex.Message}");
        }
    }

    private void ConvertToCsvButton_Click(object sender, RoutedEventArgs e)
    {
        string raw = JsonEditorTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        try
        {
            string csv = DataFormatConverter.JsonToCsv(raw);
            if (_host.CopyText(csv))
            {
                ShowFeedback("CSV olarak panoya kopyalandı ✓");
            }
        }
        catch (Exception ex)
        {
            ShowFeedback($"CSV hatası: {ex.Message}", isError: true);
        }
    }

    private void SendToDiffButton_Click(object sender, RoutedEventArgs e)
    {
        string raw = JsonEditorTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        ToolBridge.SendToTextDiff(raw, "JSON Görüntüleyici");
        ShowFeedback("Metin Karşılaştırma'ya gönderildi ✓");
    }

    private void SaveFileButton_Click(object sender, RoutedEventArgs e) => SaveCurrentFile();

    private void SaveCurrentFile()
    {
        string text = JsonEditorTextBox.Text;
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "JSON Dosyasını Kaydet",
            Filter = "JSON Dosyası (*.json)|*.json|Tüm Dosyalar (*.*)|*.*",
            FileName = string.IsNullOrEmpty(_currentFilePath) ? "veri.json" : Path.GetFileName(_currentFilePath),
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
        JsonEditorTextBox.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        JsonEditorTextBox.HorizontalScrollBarVisibility = wrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        Dispatcher.BeginInvoke(() => EditorLineGutter.Refresh(), DispatcherPriority.Render);
    }

    private void ErrorBanner_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_lastErrorLine.HasValue)
        {
            return;
        }

        if (EditorPane.Visibility != Visibility.Visible)
        {
            SplitViewRadio.IsChecked = true;
        }

        Dispatcher.BeginInvoke(() => CodeEditorNavigation.JumpToLineColumn(JsonEditorTextBox, _lastErrorLine.Value, _lastErrorColumn));
    }

    public bool HandleKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            if (TreePane.Visibility != Visibility.Visible)
            {
                SplitViewRadio.IsChecked = true;
            }

            SearchTextBox.Focus();
            SearchTextBox.SelectAll();
            return true;
        }

        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.F)
        {
            FormatCurrentJson();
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

    private async void ParseCurrentText()
    {
        long gen = ++_parseGeneration;
        string raw = JsonEditorTextBox.Text;

        if (UrlContentFetcher.LooksLikeHttpUrl(raw))
        {
            _currentRoot = null;
            _lastErrorLine = null;
            EditorLineGutter.ErrorLine = null;
            JsonTreeView.ItemsSource = null;
            TreeEmptyHint.Visibility = Visibility.Visible;
            ErrorBanner.Visibility = Visibility.Collapsed;
            SelectedPathButton.Visibility = Visibility.Collapsed;
            SearchMatchText.Visibility = Visibility.Collapsed;
            StatusDot.Fill = ReadyDotBrush;
            StatusSummaryText.Text = "URL algılandı — Getir ile yükleyebilirsiniz";
            UrlBar.OfferDetectedUrl(raw);
            return;
        }

        UrlBar.DismissDetectedUrlHint();
        JsonParseResult result;
        if (raw.Length >= AsyncParseThresholdChars)
        {
            StatusDot.Fill = ReadyDotBrush;
            StatusSummaryText.Text = "Ayrıştırılıyor...";
            result = await Task.Run(() => JsonViewerService.Parse(raw));
            if (gen != _parseGeneration || Dispatcher.HasShutdownStarted)
            {
                return;
            }
        }
        else
        {
            result = JsonViewerService.Parse(raw);
        }

        if (result.IsEmpty)
        {
            _currentRoot = null;
            _lastErrorLine = null;
            EditorLineGutter.ErrorLine = null;
            JsonTreeView.ItemsSource = null;
            TreeEmptyHint.Visibility = Visibility.Visible;
            ErrorBanner.Visibility = Visibility.Collapsed;
            SelectedPathButton.Visibility = Visibility.Collapsed;
            SearchMatchText.Visibility = Visibility.Collapsed;
            StatusDot.Fill = ReadyDotBrush;
            StatusSummaryText.Text = "Hazır";
            return;
        }

        if (!result.IsValid || result.RootNode is null)
        {
            _currentRoot = null;
            _lastErrorLine = result.ErrorLine.HasValue ? (int)Math.Min(int.MaxValue, result.ErrorLine.Value) : null;
            _lastErrorColumn = result.ErrorPosition.HasValue ? (int)Math.Min(int.MaxValue, result.ErrorPosition.Value) : 1;
            EditorLineGutter.ErrorLine = _lastErrorLine;
            JsonTreeView.ItemsSource = null;
            TreeEmptyHint.Visibility = Visibility.Visible;
            SelectedPathButton.Visibility = Visibility.Collapsed;
            SearchMatchText.Visibility = Visibility.Collapsed;

            string locationPrefix = result.ErrorLine.HasValue
                ? $"Satır {result.ErrorLine.Value}, Sütun {result.ErrorPosition ?? 1} — "
                : string.Empty;

            ErrorBannerText.Text = $"{locationPrefix}{result.ErrorMessage}";
            ErrorBanner.Visibility = Visibility.Visible;
            StatusDot.Fill = ErrorDotBrush;
            StatusSummaryText.Text = "Geçersiz JSON";
            return;
        }

        _currentRoot = result.RootNode;
        _lastErrorLine = null;
        EditorLineGutter.ErrorLine = null;
        JsonTreeView.ItemsSource = new[] { _currentRoot };
        TreeEmptyHint.Visibility = Visibility.Collapsed;
        ErrorBanner.Visibility = Visibility.Collapsed;

        StatusDot.Fill = ValidDotBrush;
        StatusSummaryText.Text = $"Geçerli JSON  •  {result.PropertyCount} alan  •  {result.NodeCount} düğüm";

        ApplySearchFilter();
    }

    private void ApplySearchFilter()
    {
        string query = SearchTextBox.Text;
        if (_currentRoot is null || string.IsNullOrWhiteSpace(query))
        {
            JsonViewerService.ApplySearch(_currentRoot, string.Empty);
            SearchMatchText.Visibility = Visibility.Collapsed;
            return;
        }

        int matches = JsonViewerService.ApplySearch(_currentRoot, query);
        SearchMatchText.Text = matches == 0 ? "Eşleşme yok" : $"{matches} eşleşme";
        SearchMatchText.Visibility = Visibility.Visible;
    }

    private void FormatCurrentJson()
    {
        string raw = JsonEditorTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        try
        {
            string formatted = JsonViewerService.FormatPretty(raw);
            SetEditorText(formatted);
            ParseCurrentText();
            ShowFeedback("Biçimlendirildi ✓");
        }
        catch
        {
            ParseCurrentText();
        }
    }

    private void MinifyCurrentJson()
    {
        string raw = JsonEditorTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        try
        {
            string minified = JsonViewerService.Minify(raw);
            SetEditorText(minified);
            ParseCurrentText();
            ShowFeedback("Sıkıştırıldı ✓");
        }
        catch
        {
            ParseCurrentText();
        }
    }

    private void SetEditorText(string text)
    {
        _parseDebounceTimer.Stop();
        _suppressTextChanged = true;
        try
        {
            JsonEditorTextBox.Text = text;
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
        _parseDebounceTimer.Stop();
        try
        {
            string content = SafeFileLoader.ReadTextSafe(filePath);
            _currentFilePath = filePath;
            SetEditorText(content);
            ParseCurrentText();
            ShowFeedback($"Yüklendi: {Path.GetFileName(filePath)}");
        }
        catch (Exception ex)
        {
            ErrorBannerText.Text = $"Dosya okunamadı: {ex.Message}";
            ErrorBanner.Visibility = Visibility.Visible;
            StatusDot.Fill = ErrorDotBrush;
            StatusSummaryText.Text = "Dosya hatası";
        }
    }

    private void ShowFeedback(string message, bool isError = false)
    {
        FeedbackText.Foreground = isError ? FeedbackErrBrush : FeedbackOkBrush;
        FeedbackText.Text = message;
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private JsonTreeNode? GetSelectedNode() => JsonTreeView.SelectedItem as JsonTreeNode;

    private void JsonEditorTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        bool isEmpty = string.IsNullOrEmpty(JsonEditorTextBox.Text);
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

        _parseDebounceTimer.Stop();
        _parseDebounceTimer.Start();
    }

    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchTextBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        ApplySearchFilter();
    }

    private void FormatButton_Click(object sender, RoutedEventArgs e) => FormatCurrentJson();

    private void MinifyButton_Click(object sender, RoutedEventArgs e) => MinifyCurrentJson();

    private void CopyJsonButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(JsonEditorTextBox.Text))
        {
            return;
        }

        if (_host.CopyText(JsonEditorTextBox.Text))
        {
            ShowFeedback("JSON panoya kopyalandı ✓");
        }
    }

    private void OpenFileButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "JSON Dosyası Aç",
            Filter = "JSON Dosyaları (*.json;*.jsonl;*.geojson;*.har)|*.json;*.jsonl;*.geojson;*.har|Tüm Dosyalar (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            LoadFromFile(dialog.FileName);
        }
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        SetEditorText(string.Empty);
        SearchTextBox.Text = string.Empty;
        ParseCurrentText();
        JsonEditorTextBox.Focus();
    }

    private void ViewMode_Changed(object sender, RoutedEventArgs e)
    {
        if (EditorColumn is null || TreeColumn is null || SplitterColumn is null)
        {
            return;
        }

        if (SplitViewRadio.IsChecked == true)
        {
            EditorPane.Visibility = Visibility.Visible;
            MainSplitter.Visibility = Visibility.Visible;
            TreePane.Visibility = Visibility.Visible;
            EditorColumn.Width = new GridLength(1, GridUnitType.Star);
            EditorColumn.MinWidth = 180;
            SplitterColumn.Width = new GridLength(10);
            TreeColumn.Width = new GridLength(1, GridUnitType.Star);
            TreeColumn.MinWidth = 180;
        }
        else if (TextOnlyRadio.IsChecked == true)
        {
            EditorPane.Visibility = Visibility.Visible;
            MainSplitter.Visibility = Visibility.Collapsed;
            TreePane.Visibility = Visibility.Collapsed;
            EditorColumn.Width = new GridLength(1, GridUnitType.Star);
            EditorColumn.MinWidth = 180;
            SplitterColumn.Width = new GridLength(0);
            TreeColumn.MinWidth = 0;
            TreeColumn.Width = new GridLength(0);
        }
        else if (TreeOnlyRadio.IsChecked == true)
        {
            EditorPane.Visibility = Visibility.Collapsed;
            MainSplitter.Visibility = Visibility.Collapsed;
            TreePane.Visibility = Visibility.Visible;
            EditorColumn.MinWidth = 0;
            EditorColumn.Width = new GridLength(0);
            SplitterColumn.Width = new GridLength(0);
            TreeColumn.Width = new GridLength(1, GridUnitType.Star);
            TreeColumn.MinWidth = 180;
        }
    }

    private void ExpandAllButton_Click(object sender, RoutedEventArgs e) =>
        JsonViewerService.SetExpandedRecursive(_currentRoot, true);

    private void CollapseAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentRoot is null)
        {
            return;
        }

        JsonViewerService.SetExpandedRecursive(_currentRoot, false);
        _currentRoot.IsExpanded = true;
    }

    private void JsonTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is JsonTreeNode node && !string.IsNullOrEmpty(node.JsonPath))
        {
            SelectedPathText.Text = node.JsonPath;
            SelectedPathButton.Visibility = Visibility.Visible;
        }
        else
        {
            SelectedPathButton.Visibility = Visibility.Collapsed;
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
        JsonTreeNode? node = GetSelectedNode();
        if (node is not null && _host.CopyText(node.CopyableValue))
        {
            ShowFeedback("Değer kopyalandı ✓");
        }
    }

    private void CopyNodePath_Click(object sender, RoutedEventArgs e)
    {
        JsonTreeNode? node = GetSelectedNode();
        if (node is not null && _host.CopyText(node.JsonPath))
        {
            ShowFeedback("JSONPath kopyalandı ✓");
        }
    }

    private void CopyNodeJson_Click(object sender, RoutedEventArgs e)
    {
        JsonTreeNode? node = GetSelectedNode();
        if (node is not null && _host.CopyText(node.RawJson))
        {
            ShowFeedback("Alt JSON kopyalandı ✓");
        }
    }

    private void ExpandBranch_Click(object sender, RoutedEventArgs e) =>
        JsonViewerService.SetExpandedRecursive(GetSelectedNode(), true);

    private void CollapseBranch_Click(object sender, RoutedEventArgs e) =>
        JsonViewerService.SetExpandedRecursive(GetSelectedNode(), false);

    private void SelectedPathButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(SelectedPathText.Text) && _host.CopyText(SelectedPathText.Text))
        {
            ShowFeedback("JSONPath kopyalandı ✓");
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

