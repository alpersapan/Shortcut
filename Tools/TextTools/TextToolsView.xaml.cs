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

namespace Shortcut.Tools.TextTools;

public partial class TextToolsView : UserControl
{
    private const int MaxUndoDepth = 40;
    private const int MaxUndoTotalChars = 8_000_000; // ~16 MB UTF-16 cap for huge pasted files

    private static readonly SolidColorBrush FeedbackOkBrush = CreateFrozenBrush(74, 222, 128);
    private static readonly SolidColorBrush FeedbackErrBrush = CreateFrozenBrush(252, 165, 165);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private readonly IToolHost _host;
    private readonly DispatcherTimer _statsDebounceTimer;
    private readonly DispatcherTimer _feedbackTimer;
    private readonly Stack<string> _undoStack = new();
    private readonly Stack<string> _redoStack = new();

    private string? _currentFilePath;
    private bool _suppressTextChanged;

    public TextToolsView(IToolHost host)
    {
        _host = host;
        InitializeComponent();
        CodeEditorNavigation.EnableCtrlWheelZoom(EditorTextBox, EditorLineGutter);

        _statsDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _statsDebounceTimer.Tick += (_, _) =>
        {
            _statsDebounceTimer.Stop();
            UpdateStatistics();
        };

        _feedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.4) };
        _feedbackTimer.Tick += (_, _) =>
        {
            _feedbackTimer.Stop();
            FeedbackText.Text = string.Empty;
        };
    }

    public void OnShown()
    {
        CheckClipboardForAutoPaste();
        Dispatcher.BeginInvoke(() => EditorTextBox.Focus());
    }

    public bool HandleKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            FindTextBox.Focus();
            FindTextBox.SelectAll();
            return true;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Enter)
        {
            CopyAndClose();
            return true;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S)
        {
            SaveCurrentFile();
            return true;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z && _undoStack.Count > 0 &&
            !FindTextBox.IsKeyboardFocusWithin && !ReplaceTextBox.IsKeyboardFocusWithin)
        {
            PerformUndo();
            return true;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Y && _redoStack.Count > 0 &&
            !FindTextBox.IsKeyboardFocusWithin && !ReplaceTextBox.IsKeyboardFocusWithin)
        {
            PerformRedo();
            return true;
        }

        return false;
    }

    private void CheckClipboardForAutoPaste()
    {
        if (!string.IsNullOrEmpty(EditorTextBox.Text))
        {
            AutoPasteButton.Visibility = Visibility.Collapsed;
            return;
        }

        try
        {
            bool hasText = Clipboard.ContainsText() && !string.IsNullOrWhiteSpace(Clipboard.GetText());
            AutoPasteButton.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        }
        catch
        {
            AutoPasteButton.Visibility = Visibility.Collapsed;
        }
    }

    private void ApplyTransform(Func<string, TextTransformResult> transform)
    {
        string fullText = EditorTextBox.Text;
        if (string.IsNullOrEmpty(fullText))
        {
            return;
        }

        try
        {
            int selStart = EditorTextBox.SelectionStart;
            int selLen = EditorTextBox.SelectionLength;
            bool hasSelection = selLen > 0 && selStart + selLen <= fullText.Length;

            string target = hasSelection ? fullText.Substring(selStart, selLen) : fullText;
            TextTransformResult res = transform(target);

            string nextFull = hasSelection
                ? string.Concat(fullText.AsSpan(0, selStart), res.Text, fullText.AsSpan(selStart + selLen))
                : res.Text;

            if (!string.Equals(nextFull, fullText, StringComparison.Ordinal))
            {
                PushUndoState(fullText);
                SetEditorText(nextFull);
                if (hasSelection)
                {
                    EditorTextBox.Select(selStart, res.Text.Length);
                }
            }

            ShowFeedback(res.Summary);
        }
        catch (Exception ex)
        {
            ShowFeedback($"İşlem hatası: {ex.Message}", isError: true);
        }
    }

    private void PushUndoState(string previousText)
    {
        _undoStack.Push(previousText);
        _redoStack.Clear();

        // Enforce both entry count cap and memory budget cap (always keeping at least the most recent snapshot).
        if (_undoStack.Count > 1)
        {
            var kept = new List<string>(Math.Min(_undoStack.Count, MaxUndoDepth));
            long totalChars = 0;
            foreach (string entry in _undoStack)
            {
                if (kept.Count > 0 && (kept.Count >= MaxUndoDepth || totalChars + entry.Length > MaxUndoTotalChars))
                {
                    break;
                }

                kept.Add(entry);
                totalChars += entry.Length;
            }

            if (kept.Count < _undoStack.Count)
            {
                _undoStack.Clear();
                for (int i = kept.Count - 1; i >= 0; i--)
                {
                    _undoStack.Push(kept[i]);
                }
            }
        }

        UpdateUndoRedoButtons();
    }

    private void PerformUndo()
    {
        if (_undoStack.Count == 0)
        {
            return;
        }

        _redoStack.Push(EditorTextBox.Text);
        SetEditorText(_undoStack.Pop());
        UpdateUndoRedoButtons();
        ShowFeedback("Geri alındı ↶");
    }

    private void PerformRedo()
    {
        if (_redoStack.Count == 0)
        {
            return;
        }

        _undoStack.Push(EditorTextBox.Text);
        SetEditorText(_redoStack.Pop());
        UpdateUndoRedoButtons();
        ShowFeedback("İleri alındı ↷");
    }

    private void UpdateUndoRedoButtons()
    {
        UndoButton.IsEnabled = _undoStack.Count > 0;
        RedoButton.IsEnabled = _redoStack.Count > 0;
    }

    private void SetEditorText(string text)
    {
        _statsDebounceTimer.Stop();
        _suppressTextChanged = true;
        try
        {
            EditorTextBox.Text = text;
            EditorPlaceholder.Visibility = string.IsNullOrEmpty(text) ? Visibility.Visible : Visibility.Collapsed;
            if (!string.IsNullOrEmpty(text))
            {
                AutoPasteButton.Visibility = Visibility.Collapsed;
            }
        }
        finally
        {
            _suppressTextChanged = false;
        }

        UpdateStatistics();
    }

    private void UpdateStatistics()
    {
        TextStatistics stats = TextToolsService.Analyze(EditorTextBox.Text);
        StatsText.Text = stats.LineCount > 1
            ? $"{stats.CharCount} karakter • {stats.WordCount} kelime • {stats.LineCount} satır • {stats.UniqueLineCount} benzersiz"
            : $"{stats.CharCount} karakter • {stats.WordCount} kelime • {stats.LineCount} satır";
    }

    private void ShowFeedback(string message, bool isError = false)
    {
        FeedbackText.Foreground = isError ? FeedbackErrBrush : FeedbackOkBrush;
        FeedbackText.Text = message;
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private void CopyAndClose()
    {
        if (string.IsNullOrEmpty(EditorTextBox.Text))
        {
            return;
        }

        _host.CopyTextAndClose(EditorTextBox.Text);
    }

    private void SaveCurrentFile()
    {
        string text = EditorTextBox.Text;
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Metin Dosyasını Kaydet",
            Filter = "Metin Dosyası (*.txt)|*.txt|SQL Dosyası (*.sql)|*.sql|CSV Dosyası (*.csv)|*.csv|Tüm Dosyalar (*.*)|*.*",
            FileName = string.IsNullOrEmpty(_currentFilePath) ? "metin.txt" : Path.GetFileName(_currentFilePath),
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
                ShowFeedback($"Kaydetme hatası: {ex.Message}", isError: true);
            }
        }
    }

    private void LoadFromFile(string path)
    {
        try
        {
            string content = SafeFileLoader.ReadTextSafe(path);
            if (!string.IsNullOrEmpty(EditorTextBox.Text))
            {
                PushUndoState(EditorTextBox.Text);
            }

            _currentFilePath = path;
            SetEditorText(content);
            ShowFeedback($"Yüklendi: {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            ShowFeedback($"Dosya okunamadı: {ex.Message}", isError: true);
        }
    }

    // --- Event Handlers ---

    private void EditorTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        bool isEmpty = string.IsNullOrEmpty(EditorTextBox.Text);
        EditorPlaceholder.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
        if (!isEmpty)
        {
            AutoPasteButton.Visibility = Visibility.Collapsed;
        }

        if (_suppressTextChanged)
        {
            return;
        }

        _statsDebounceTimer.Stop();
        _statsDebounceTimer.Start();
    }

    private void EditorTextBox_SelectionChanged(object sender, RoutedEventArgs e)
    {
        SelectionHintText.Visibility = EditorTextBox.SelectionLength > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void FindReplaceInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        FindPlaceholder.Visibility = string.IsNullOrEmpty(FindTextBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        ReplacePlaceholder.Visibility = string.IsNullOrEmpty(ReplaceTextBox.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FindReplace_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ReplaceAllButton_Click(sender, new RoutedEventArgs());
        }
    }

    private void ReplaceAllButton_Click(object sender, RoutedEventArgs e) =>
        ApplyTransform(t => TextToolsService.ReplaceAll(
            t,
            FindTextBox.Text,
            ReplaceTextBox.Text,
            caseSensitive: CaseSensitiveToggle.IsChecked == true,
            useRegex: RegexToggle.IsChecked == true));

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(EditorTextBox.Text))
        {
            return;
        }

        if (_host.CopyText(EditorTextBox.Text))
        {
            ShowFeedback("Panoya kopyalandı ✓");
        }
    }

    private void CopyAndCloseButton_Click(object sender, RoutedEventArgs e) => CopyAndClose();

    private void UndoButton_Click(object sender, RoutedEventArgs e) => PerformUndo();

    private void RedoButton_Click(object sender, RoutedEventArgs e) => PerformRedo();

    private void OpenFileButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Metin Dosyası Aç",
            Filter = "Metin Dosyaları (*.txt;*.csv;*.sql;*.log;*.md;*.json;*.xml)|*.txt;*.csv;*.sql;*.log;*.md;*.json;*.xml|Tüm Dosyalar (*.*)|*.*"
        };

        if (dialog.ShowDialog() == true)
        {
            LoadFromFile(dialog.FileName);
        }
    }

    private void SaveFileButton_Click(object sender, RoutedEventArgs e) => SaveCurrentFile();

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(EditorTextBox.Text))
        {
            PushUndoState(EditorTextBox.Text);
        }

        SetEditorText(string.Empty);
        EditorTextBox.Focus();
    }

    private void AutoPasteButton_Click(object sender, RoutedEventArgs e)
    {
        AutoPasteButton.Visibility = Visibility.Collapsed;
        try
        {
            if (Clipboard.ContainsText())
            {
                SetEditorText(Clipboard.GetText());
                ShowFeedback("Panodaki metin yapıştırıldı ✓");
            }
        }
        catch (Exception ex)
        {
            ShowFeedback($"Pano okunamadı: {ex.Message}", isError: true);
        }
    }

    private void WordWrapToggle_Click(object sender, RoutedEventArgs e)
    {
        bool wrap = WordWrapToggle.IsChecked == true;
        EditorTextBox.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        EditorTextBox.HorizontalScrollBarVisibility = wrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        Dispatcher.BeginInvoke(() => EditorLineGutter.Refresh(), DispatcherPriority.Render);
    }

    // Group 1: Case & Naming
    private void UpperButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.ToUpperTurkish);
    private void LowerButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.ToLowerTurkish);
    private void TitleButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.ToTitleCaseTurkish);
    private void SentenceButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.ToSentenceCaseTurkish);
    private void CamelButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.ToCamelCase);
    private void PascalButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.ToPascalCase);
    private void SnakeButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.ToSnakeCase);
    private void KebabButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.ToKebabCase);

    // Group 2: Line & Cleanup
    private void DedupeButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.RemoveDuplicateLines);
    private void RemoveEmptyButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.RemoveEmptyLines);
    private void TrimButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.TrimLines);
    private void CollapseSpacesButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.CollapseSpaces);
    private void SortAscButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(t => TextToolsService.SortLines(t, descending: false));
    private void SortDescButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(t => TextToolsService.SortLines(t, descending: true));
    private void ReverseLinesButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.ReverseLines);
    private void NumberLinesButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.AddLineNumbers);

    // Group 3: List <-> SQL & Format
    private void SqlQuotedButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.ToSqlInQuoted);
    private void SqlNumericButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.ToSqlInNumeric);
    private void JoinCommaButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(t => TextToolsService.JoinWithSeparator(t, ", "));
    private void JoinSemicolonButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(t => TextToolsService.JoinWithSeparator(t, "; "));
    private void JoinPipeButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(t => TextToolsService.JoinWithSeparator(t, " | "));
    private void SplitLinesButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.SplitToLines);
    private void JsonArrayButton_Click(object sender, RoutedEventArgs e) => ApplyTransform(TextToolsService.ToJsonArray);

    private void UserControl_PreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void UserControl_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            LoadFromFile(files[0]);
            e.Handled = true;
        }
    }
}

