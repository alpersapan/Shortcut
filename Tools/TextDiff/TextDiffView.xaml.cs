using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Shortcut.Core;
using Shortcut.UI;

namespace Shortcut.Tools.TextDiff;

public static class DiffInlineHelper
{
    private static readonly SolidColorBrush RemovedHighlightBg = CreateFrozenBrush(127, 29, 29);
    private static readonly SolidColorBrush RemovedHighlightFg = CreateFrozenBrush(254, 226, 226);
    private static readonly SolidColorBrush AddedHighlightBg = CreateFrozenBrush(20, 83, 45);
    private static readonly SolidColorBrush AddedHighlightFg = CreateFrozenBrush(220, 252, 231);

    public static readonly DependencyProperty SpansProperty = DependencyProperty.RegisterAttached(
        "Spans",
        typeof(IReadOnlyList<DiffInlineSpan>),
        typeof(DiffInlineHelper),
        new PropertyMetadata(null, OnSpansChanged));

    public static readonly DependencyProperty IsRemovedSideProperty = DependencyProperty.RegisterAttached(
        "IsRemovedSide",
        typeof(bool),
        typeof(DiffInlineHelper),
        new PropertyMetadata(false, OnSpansChanged));

    public static IReadOnlyList<DiffInlineSpan>? GetSpans(DependencyObject obj) =>
        (IReadOnlyList<DiffInlineSpan>?)obj.GetValue(SpansProperty);

    public static void SetSpans(DependencyObject obj, IReadOnlyList<DiffInlineSpan>? value) =>
        obj.SetValue(SpansProperty, value);

    public static bool GetIsRemovedSide(DependencyObject obj) =>
        (bool)obj.GetValue(IsRemovedSideProperty);

    public static void SetIsRemovedSide(DependencyObject obj, bool value) =>
        obj.SetValue(IsRemovedSideProperty, value);

    private static void OnSpansChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb)
        {
            return;
        }

        tb.Inlines.Clear();
        IReadOnlyList<DiffInlineSpan>? spans = GetSpans(tb);
        if (spans is null || spans.Count == 0)
        {
            return;
        }

        bool isRemoved = GetIsRemovedSide(tb);
        Brush hlBg = isRemoved ? RemovedHighlightBg : AddedHighlightBg;
        Brush hlFg = isRemoved ? RemovedHighlightFg : AddedHighlightFg;

        foreach (DiffInlineSpan span in spans)
        {
            if (span.Text.Length == 0)
            {
                continue;
            }

            var run = new Run(span.Text);
            if (span.IsHighlighted)
            {
                run.Background = hlBg;
                run.Foreground = hlFg;
                run.FontWeight = FontWeights.SemiBold;
            }

            tb.Inlines.Add(run);
        }
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var bsh = new SolidColorBrush(Color.FromRgb(r, g, b));
        bsh.Freeze();
        return bsh;
    }
}

public partial class TextDiffView : UserControl
{
    private static readonly SolidColorBrush ReadyDotBrush = CreateFrozenBrush(107, 114, 128);
    private static readonly SolidColorBrush IdenticalDotBrush = CreateFrozenBrush(34, 197, 94);
    private static readonly SolidColorBrush ChangedDotBrush = CreateFrozenBrush(167, 139, 250);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private readonly IToolHost _host;
    private readonly DispatcherTimer _diffDebounceTimer;
    private readonly DispatcherTimer _feedbackTimer;

    private DiffResult _lastResult = new([], [], 0, 0, 0, 0, IsEmpty: true);
    private List<int> _changeRowIndices = [];
    private int _currentChangeIdx = -1;
    private bool _suppressTextChanged;

    public TextDiffView(IToolHost host)
    {
        _host = host;
        InitializeComponent();
        CodeEditorNavigation.EnableCtrlWheelZoom(LeftEditorTextBox, LeftLineGutter);
        CodeEditorNavigation.EnableCtrlWheelZoom(RightEditorTextBox, RightLineGutter);

        _diffDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _diffDebounceTimer.Tick += (_, _) =>
        {
            _diffDebounceTimer.Stop();
            RecomputeDiff();
        };

        _feedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _feedbackTimer.Tick += (_, _) =>
        {
            _feedbackTimer.Stop();
            FeedbackText.Text = string.Empty;
        };
    }

    public void ReceiveIncomingContent(string content, string? sourceLabel = null)
    {
        if (string.IsNullOrWhiteSpace(LeftEditorTextBox.Text))
        {
            SetEditorTexts(content, RightEditorTextBox.Text);
            RecomputeDiff();
            ShowFeedback(sourceLabel is not null ? $"{sourceLabel} → Sol panele yüklendi ✓" : "Sol panele yüklendi ✓");
        }
        else
        {
            SetEditorTexts(LeftEditorTextBox.Text, content);
            RecomputeDiff();
            ShowFeedback(sourceLabel is not null ? $"{sourceLabel} → Sağ panele yüklendi ✓" : "Sağ panele yüklendi ✓");
        }
    }

    public void OnShown()
    {
        Dispatcher.BeginInvoke(() => LeftEditorTextBox.Focus());
    }

    public bool HandleKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F8)
        {
            if (Keyboard.Modifiers == ModifierKeys.Shift)
            {
                NavigateDiff(-1);
            }
            else if (Keyboard.Modifiers == ModifierKeys.None)
            {
                NavigateDiff(+1);
            }

            return true;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S)
        {
            SaveUnifiedDiff();
            return true;
        }

        return false;
    }

    private void RecomputeDiff()
    {
        var options = new DiffOptions(
            IgnoreWhitespace: IgnoreWhitespaceToggle.IsChecked == true,
            IgnoreCase: IgnoreCaseToggle.IsChecked == true,
            OnlyDifferences: OnlyDiffsToggle.IsChecked == true);

        _lastResult = TextDiffService.Compute(LeftEditorTextBox.Text, RightEditorTextBox.Text, options);

        SideBySideDiffList.ItemsSource = _lastResult.SideBySideRows;
        UnifiedDiffList.ItemsSource = _lastResult.UnifiedRows;

        bool showEmpty = _lastResult.IsEmpty;
        DiffEmptyHint.Visibility = showEmpty ? Visibility.Visible : Visibility.Collapsed;

        RebuildChangeIndices();

        if (_lastResult.IsEmpty)
        {
            StatusDot.Fill = ReadyDotBrush;
            StatusSummaryText.Text = "Hazır";
            DiffNavCounterText.Text = string.Empty;
            return;
        }

        if (_lastResult.AreIdentical)
        {
            StatusDot.Fill = IdenticalDotBrush;
            StatusSummaryText.Text = $"Metinler birebir aynı ✓  •  {_lastResult.UnchangedCount} satır";
            DiffNavCounterText.Text = "0 fark";
            return;
        }

        StatusDot.Fill = ChangedDotBrush;
        StatusSummaryText.Text =
            $"+{_lastResult.AddedCount} eklenen  •  −{_lastResult.RemovedCount} silinen  •  ~{_lastResult.ModifiedCount} değişen  •  ={_lastResult.UnchangedCount} aynı";
        DiffNavCounterText.Text = $"{_changeRowIndices.Count} fark bloğu";
    }

    private void RebuildChangeIndices()
    {
        _changeRowIndices = [];
        _currentChangeIdx = -1;

        bool isUnified = UnifiedOnlyRadio.IsChecked == true;
        bool inHunk = false;

        if (isUnified)
        {
            for (int i = 0; i < _lastResult.UnifiedRows.Count; i++)
            {
                bool changed = _lastResult.UnifiedRows[i].Kind is DiffLineKind.Added or DiffLineKind.Removed;
                if (changed && !inHunk)
                {
                    _changeRowIndices.Add(i);
                    inHunk = true;
                }
                else if (!changed)
                {
                    inHunk = false;
                }
            }
        }
        else
        {
            for (int i = 0; i < _lastResult.SideBySideRows.Count; i++)
            {
                bool changed = _lastResult.SideBySideRows[i].IsChanged;
                if (changed && !inHunk)
                {
                    _changeRowIndices.Add(i);
                    inHunk = true;
                }
                else if (!changed)
                {
                    inHunk = false;
                }
            }
        }
    }

    private void NavigateDiff(int delta)
    {
        if (_changeRowIndices.Count == 0)
        {
            return;
        }

        if (_currentChangeIdx < 0)
        {
            _currentChangeIdx = delta > 0 ? 0 : _changeRowIndices.Count - 1;
        }
        else
        {
            _currentChangeIdx = (_currentChangeIdx + delta + _changeRowIndices.Count) % _changeRowIndices.Count;
        }

        int rowIndex = _changeRowIndices[_currentChangeIdx];
        ListBox activeList = UnifiedOnlyRadio.IsChecked == true ? UnifiedDiffList : SideBySideDiffList;

        if (rowIndex >= 0 && rowIndex < activeList.Items.Count)
        {
            activeList.SelectedIndex = rowIndex;
            activeList.ScrollIntoView(activeList.Items[rowIndex]);
            DiffNavCounterText.Text = $"Fark {_currentChangeIdx + 1} / {_changeRowIndices.Count}";
        }
    }

    private void SetEditorTexts(string left, string right)
    {
        _diffDebounceTimer.Stop();
        _suppressTextChanged = true;
        try
        {
            LeftEditorTextBox.Text = left;
            RightEditorTextBox.Text = right;
            LeftPlaceholder.Visibility = string.IsNullOrEmpty(left) ? Visibility.Visible : Visibility.Collapsed;
            RightPlaceholder.Visibility = string.IsNullOrEmpty(right) ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _suppressTextChanged = false;
        }
    }

    private void ShowFeedback(string message)
    {
        FeedbackText.Text = message;
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private void SaveUnifiedDiff()
    {
        if (_lastResult.IsEmpty)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Fark Çıktısını Kaydet",
            Filter = "Diff Dosyası (*.diff;*.patch)|*.diff;*.patch|Metin Dosyası (*.txt)|*.txt|Tüm Dosyalar (*.*)|*.*",
            FileName = "fark.diff"
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                string diffText = TextDiffService.ToUnifiedDiffText(_lastResult);
                File.WriteAllText(dialog.FileName, diffText, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                ShowFeedback($"Kaydedildi: {Path.GetFileName(dialog.FileName)} ✓");
            }
            catch (Exception ex)
            {
                ShowFeedback($"Kaydetme hatası: {ex.Message}");
            }
        }
    }

    private void InputEditor_TextChanged(object sender, TextChangedEventArgs e)
    {
        LeftPlaceholder.Visibility = string.IsNullOrEmpty(LeftEditorTextBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        RightPlaceholder.Visibility = string.IsNullOrEmpty(RightEditorTextBox.Text) ? Visibility.Visible : Visibility.Collapsed;

        if (_suppressTextChanged)
        {
            return;
        }

        _diffDebounceTimer.Stop();
        _diffDebounceTimer.Start();
    }

    private void AutoFormatButton_Click(object sender, RoutedEventArgs e)
    {
        bool leftFmt = TextDiffService.TryAutoFormatStructured(LeftEditorTextBox.Text, out string newLeft, out string leftKind);
        bool rightFmt = TextDiffService.TryAutoFormatStructured(RightEditorTextBox.Text, out string newRight, out string rightKind);

        if (!leftFmt && !rightFmt)
        {
            ShowFeedback("Biçimlendirilecek geçerli JSON/XML algılanmadı.");
            return;
        }

        SetEditorTexts(newLeft, newRight);
        RecomputeDiff();
        string kindLabel = !string.IsNullOrEmpty(leftKind) ? leftKind : rightKind;
        ShowFeedback($"{kindLabel} biçimlendirildi ve karşılaştırıldı ✓");
    }

    private void SwapButton_Click(object sender, RoutedEventArgs e)
    {
        SetEditorTexts(RightEditorTextBox.Text, LeftEditorTextBox.Text);
        RecomputeDiff();
        ShowFeedback("Sol ve sağ değiştirildi ⇄");
    }

    private void OptionToggle_Click(object sender, RoutedEventArgs e) => RecomputeDiff();

    private void PrevDiffButton_Click(object sender, RoutedEventArgs e) => NavigateDiff(-1);

    private void NextDiffButton_Click(object sender, RoutedEventArgs e) => NavigateDiff(+1);

    private void CopyDiffButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastResult.IsEmpty)
        {
            return;
        }

        string diffText = TextDiffService.ToUnifiedDiffText(_lastResult);
        if (_host.CopyText(diffText))
        {
            ShowFeedback("Diff çıktısı panoya kopyalandı ✓");
        }
    }

    private void SaveDiffButton_Click(object sender, RoutedEventArgs e) => SaveUnifiedDiff();

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        SetEditorTexts(string.Empty, string.Empty);
        RecomputeDiff();
        LeftEditorTextBox.Focus();
    }

    private void LayoutMode_Changed(object sender, RoutedEventArgs e)
    {
        if (InputRow is null || DiffRow is null || SideBySideDiffList is null || UnifiedDiffList is null)
        {
            return;
        }

        if (SplitLayoutRadio.IsChecked == true)
        {
            InputsGrid.Visibility = Visibility.Visible;
            HorizontalSplitter.Visibility = Visibility.Visible;
            InputRow.MinHeight = 120;
            InputRow.Height = new GridLength(0.95, GridUnitType.Star);
            HorizontalSplitterRow.Height = new GridLength(10);
            DiffRow.Height = new GridLength(1.35, GridUnitType.Star);
            SideBySideDiffList.Visibility = Visibility.Visible;
            UnifiedDiffList.Visibility = Visibility.Collapsed;
            DiffPaneTitle.Text = "Fark Sonucu (Yan Yana)";
        }
        else if (SideOnlyRadio.IsChecked == true)
        {
            InputsGrid.Visibility = Visibility.Collapsed;
            HorizontalSplitter.Visibility = Visibility.Collapsed;
            InputRow.MinHeight = 0;
            InputRow.Height = new GridLength(0);
            HorizontalSplitterRow.Height = new GridLength(0);
            DiffRow.Height = new GridLength(1, GridUnitType.Star);
            SideBySideDiffList.Visibility = Visibility.Visible;
            UnifiedDiffList.Visibility = Visibility.Collapsed;
            DiffPaneTitle.Text = "Fark Sonucu (Yan Yana)";
        }
        else if (UnifiedOnlyRadio.IsChecked == true)
        {
            InputsGrid.Visibility = Visibility.Collapsed;
            HorizontalSplitter.Visibility = Visibility.Collapsed;
            InputRow.MinHeight = 0;
            InputRow.Height = new GridLength(0);
            HorizontalSplitterRow.Height = new GridLength(0);
            DiffRow.Height = new GridLength(1, GridUnitType.Star);
            SideBySideDiffList.Visibility = Visibility.Collapsed;
            UnifiedDiffList.Visibility = Visibility.Visible;
            DiffPaneTitle.Text = "Fark Sonucu (Birleşik)";
        }

        RebuildChangeIndices();
    }

    private void WrapToggle_Click(object sender, RoutedEventArgs e)
    {
        bool leftWrap = LeftWrapToggle.IsChecked == true;
        LeftEditorTextBox.TextWrapping = leftWrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        LeftEditorTextBox.HorizontalScrollBarVisibility = leftWrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;

        bool rightWrap = RightWrapToggle.IsChecked == true;
        RightEditorTextBox.TextWrapping = rightWrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        RightEditorTextBox.HorizontalScrollBarVisibility = rightWrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;

        Dispatcher.BeginInvoke(() =>
        {
            LeftLineGutter.Refresh();
            RightLineGutter.Refresh();
        }, DispatcherPriority.Render);
    }

    private void OpenLeftFile_Click(object sender, RoutedEventArgs e) => OpenFileInto(isLeft: true);

    private void OpenRightFile_Click(object sender, RoutedEventArgs e) => OpenFileInto(isLeft: false);

    private void OpenFileInto(bool isLeft)
    {
        var dialog = new OpenFileDialog
        {
            Title = isLeft ? "Orijinal Dosyayı Aç" : "Yeni Dosyayı Aç",
            Filter = "Metin / Kod Dosyaları (*.txt;*.json;*.xml;*.html;*.cs;*.css;*.js;*.sql;*.md;*.csv;*.log)|*.txt;*.json;*.xml;*.html;*.cs;*.css;*.js;*.sql;*.md;*.csv;*.log|Tüm Dosyalar (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            LoadDroppedOrPickedFile(dialog.FileName, isLeft);
        }
    }

    private void LoadDroppedOrPickedFile(string path, bool isLeft)
    {
        try
        {
            string content = SafeFileLoader.ReadTextSafe(path);
            if (isLeft)
            {
                SetEditorTexts(content, RightEditorTextBox.Text);
            }
            else
            {
                SetEditorTexts(LeftEditorTextBox.Text, content);
            }

            RecomputeDiff();
            ShowFeedback($"Yüklendi: {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            ShowFeedback($"Dosya okunamadı: {ex.Message}");
        }
    }

    private void EditorBorder_PreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void LeftEditor_Drop(object sender, DragEventArgs e) => HandleDrop(e, isLeft: true);

    private void RightEditor_Drop(object sender, DragEventArgs e) => HandleDrop(e, isLeft: false);

    private void HandleDrop(DragEventArgs e, bool isLeft)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            LoadDroppedOrPickedFile(files[0], isLeft);
            e.Handled = true;
        }
    }
}

