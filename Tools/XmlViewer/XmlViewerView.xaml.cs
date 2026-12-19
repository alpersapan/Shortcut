using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Shortcut.Core;

namespace Shortcut.Tools.XmlViewer;

public partial class XmlViewerView : UserControl
{
    private static readonly SolidColorBrush ReadyDotBrush = new(Color.FromRgb(107, 114, 128));
    private static readonly SolidColorBrush ValidDotBrush = new(Color.FromRgb(34, 197, 94));
    private static readonly SolidColorBrush ErrorDotBrush = new(Color.FromRgb(239, 68, 68));

    private readonly IToolHost _host;
    private readonly DispatcherTimer _parseDebounceTimer;
    private readonly DispatcherTimer _feedbackTimer;

    private XmlTreeNode? _currentRoot;
    private bool _suppressTextChanged;

    public XmlViewerView(IToolHost host)
    {
        _host = host;
        InitializeComponent();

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
        Dispatcher.BeginInvoke(() => XmlEditorTextBox.Focus());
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
            FormatCurrentXml();
            return true;
        }

        return false;
    }

    private void ParseCurrentText()
    {
        string raw = XmlEditorTextBox.Text;
        XmlParseResult result = XmlViewerService.Parse(raw);

        if (result.IsEmpty)
        {
            _currentRoot = null;
            XmlTreeView.ItemsSource = null;
            TreeEmptyHint.Visibility = Visibility.Visible;
            ErrorBanner.Visibility = Visibility.Collapsed;
            SelectedXPathButton.Visibility = Visibility.Collapsed;
            SearchMatchText.Visibility = Visibility.Collapsed;
            StatusDot.Fill = ReadyDotBrush;
            StatusSummaryText.Text = "Hazır";
            return;
        }

        if (!result.IsValid || result.RootNode is null)
        {
            _currentRoot = null;
            XmlTreeView.ItemsSource = null;
            TreeEmptyHint.Visibility = Visibility.Visible;
            SelectedXPathButton.Visibility = Visibility.Collapsed;
            SearchMatchText.Visibility = Visibility.Collapsed;

            string locationPrefix = result.ErrorLine.HasValue
                ? $"Satır {result.ErrorLine.Value}, Sütun {result.ErrorPosition ?? 1} — "
                : string.Empty;

            ErrorBannerText.Text = $"{locationPrefix}{result.ErrorMessage}";
            ErrorBanner.Visibility = Visibility.Visible;
            StatusDot.Fill = ErrorDotBrush;
            StatusSummaryText.Text = "Geçersiz XML";
            return;
        }

        _currentRoot = result.RootNode;
        XmlTreeView.ItemsSource = new[] { _currentRoot };
        TreeEmptyHint.Visibility = Visibility.Collapsed;
        ErrorBanner.Visibility = Visibility.Collapsed;

        StatusDot.Fill = ValidDotBrush;
        StatusSummaryText.Text = $"Geçerli XML  •  {result.ElementCount} element  •  {result.AttributeCount} öznitelik";

        ApplySearchFilter();
    }

    private void ApplySearchFilter()
    {
        string query = SearchTextBox.Text;
        if (_currentRoot is null || string.IsNullOrWhiteSpace(query))
        {
            XmlViewerService.ApplySearch(_currentRoot, string.Empty);
            SearchMatchText.Visibility = Visibility.Collapsed;
            return;
        }

        int matches = XmlViewerService.ApplySearch(_currentRoot, query);
        SearchMatchText.Text = matches == 0 ? "Eşleşme yok" : $"{matches} eşleşme";
        SearchMatchText.Visibility = Visibility.Visible;
    }

    private void FormatCurrentXml()
    {
        string raw = XmlEditorTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        try
        {
            string formatted = XmlViewerService.FormatPretty(raw);
            SetEditorText(formatted);
            ParseCurrentText();
            ShowFeedback("Biçimlendirildi ✓");
        }
        catch
        {
            ParseCurrentText();
        }
    }

    private void MinifyCurrentXml()
    {
        string raw = XmlEditorTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        try
        {
            string minified = XmlViewerService.Minify(raw);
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
            XmlEditorTextBox.Text = text;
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
            string content = File.ReadAllText(filePath);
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

    private void ShowFeedback(string message)
    {
        FeedbackText.Text = message;
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private XmlTreeNode? GetSelectedNode() => XmlTreeView.SelectedItem as XmlTreeNode;

    private void XmlEditorTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        EditorPlaceholder.Visibility = string.IsNullOrEmpty(XmlEditorTextBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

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

    private void FormatButton_Click(object sender, RoutedEventArgs e) => FormatCurrentXml();

    private void MinifyButton_Click(object sender, RoutedEventArgs e) => MinifyCurrentXml();

    private void CopyXmlButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(XmlEditorTextBox.Text))
        {
            return;
        }

        if (_host.CopyText(XmlEditorTextBox.Text))
        {
            ShowFeedback("XML panoya kopyalandı ✓");
        }
    }

    private void OpenFileButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "XML Dosyası Aç",
            Filter = "XML Dosyaları (*.xml;*.config;*.xaml;*.csproj;*.svg)|*.xml;*.config;*.xaml;*.csproj;*.svg|Tüm Dosyalar (*.*)|*.*"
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
        XmlEditorTextBox.Focus();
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
        XmlViewerService.SetExpandedRecursive(_currentRoot, true);

    private void CollapseAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentRoot is null)
        {
            return;
        }

        XmlViewerService.SetExpandedRecursive(_currentRoot, false);
        _currentRoot.IsExpanded = true;
    }

    private void XmlTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is XmlTreeNode node && !string.IsNullOrEmpty(node.XPath))
        {
            SelectedXPathText.Text = node.XPath;
            SelectedXPathButton.Visibility = Visibility.Visible;
        }
        else
        {
            SelectedXPathButton.Visibility = Visibility.Collapsed;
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
        XmlTreeNode? node = GetSelectedNode();
        if (node is not null && _host.CopyText(node.CopyableValue))
        {
            ShowFeedback("Değer kopyalandı ✓");
        }
    }

    private void CopyNodeXPath_Click(object sender, RoutedEventArgs e)
    {
        XmlTreeNode? node = GetSelectedNode();
        if (node is not null && _host.CopyText(node.XPath))
        {
            ShowFeedback("XPath kopyalandı ✓");
        }
    }

    private void CopyNodeXml_Click(object sender, RoutedEventArgs e)
    {
        XmlTreeNode? node = GetSelectedNode();
        if (node is not null && _host.CopyText(node.RawXml))
        {
            ShowFeedback("Alt XML kopyalandı ✓");
        }
    }

    private void ExpandBranch_Click(object sender, RoutedEventArgs e) =>
        XmlViewerService.SetExpandedRecursive(GetSelectedNode(), true);

    private void CollapseBranch_Click(object sender, RoutedEventArgs e) =>
        XmlViewerService.SetExpandedRecursive(GetSelectedNode(), false);

    private void SelectedXPathButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(SelectedXPathText.Text) && _host.CopyText(SelectedXPathText.Text))
        {
            ShowFeedback("XPath kopyalandı ✓");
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

