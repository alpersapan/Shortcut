using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Shortcut.UI;

/// <summary>
/// Lightweight, zero-allocation-per-keystroke line number gutter synchronized with any WPF TextBox.
/// Renders only visible logical line numbers at exact Y positions, so it stays accurate even with Word Wrap enabled.
/// </summary>
public sealed class LineNumberGutter : FrameworkElement
{
    private static readonly SolidColorBrush GutterBackground = CreateFrozenBrush(23, 27, 37);
    private static readonly SolidColorBrush GutterBorder = CreateFrozenBrush(44, 49, 64);
    private static readonly SolidColorBrush NormalNumberBrush = CreateFrozenBrush(96, 106, 128);
    private static readonly SolidColorBrush ActiveNumberBrush = CreateFrozenBrush(180, 194, 220);
    private static readonly SolidColorBrush ErrorNumberBrush = CreateFrozenBrush(248, 113, 113);
    private static readonly SolidColorBrush ErrorRowBgBrush = CreateFrozenBrush(68, 24, 30);
    private static readonly Pen RightBorderPen = CreateFrozenPen(GutterBorder, 1.0);
    private static readonly Typeface MonoTypeface = new(new FontFamily("Cascadia Mono, Consolas, Courier New"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface MonoBoldTypeface = new(new FontFamily("Cascadia Mono, Consolas, Courier New"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public static readonly DependencyProperty TargetEditorProperty = DependencyProperty.Register(
        nameof(TargetEditor),
        typeof(TextBox),
        typeof(LineNumberGutter),
        new PropertyMetadata(null, OnTargetEditorChanged));

    public static readonly DependencyProperty ErrorLineProperty = DependencyProperty.Register(
        nameof(ErrorLine),
        typeof(int?),
        typeof(LineNumberGutter),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private ScrollViewer? _scrollViewer;
    private int _cachedLineCount = 1;
    private bool _pendingLayoutRetry;

    public LineNumberGutter()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        MinWidth = 38;
    }

    public TextBox? TargetEditor
    {
        get => (TextBox?)GetValue(TargetEditorProperty);
        set => SetValue(TargetEditorProperty, value);
    }

    /// <summary>
    /// Optional 1-based line number to highlight in red.
    /// </summary>
    public int? ErrorLine
    {
        get => (int?)GetValue(ErrorLineProperty);
        set => SetValue(ErrorLineProperty, value);
    }

    private static void OnTargetEditorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not LineNumberGutter gutter)
        {
            return;
        }

        if (e.OldValue is TextBox oldBox)
        {
            gutter.Detach(oldBox);
        }

        if (e.NewValue is TextBox newBox)
        {
            gutter.Attach(newBox);
        }
    }

    private void Attach(TextBox editor)
    {
        editor.Loaded += Editor_Loaded;
        editor.TextChanged += Editor_TextChanged;
        editor.SelectionChanged += Editor_SelectionChanged;
        editor.SizeChanged += Editor_SizeChanged;
        HookScrollViewer(editor);
        UpdateWidthForLineCount(CountLogicalLines(editor.Text));
        InvalidateVisual();
    }

    private void Detach(TextBox editor)
    {
        editor.Loaded -= Editor_Loaded;
        editor.TextChanged -= Editor_TextChanged;
        editor.SelectionChanged -= Editor_SelectionChanged;
        editor.SizeChanged -= Editor_SizeChanged;
        UnhookScrollViewer();
    }

    private void Editor_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox editor)
        {
            HookScrollViewer(editor);
            InvalidateVisual();
        }
    }

    private void Editor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox editor)
        {
            UpdateWidthForLineCount(CountLogicalLines(editor.Text));
            InvalidateVisual();
        }
    }

    private void Editor_SelectionChanged(object sender, RoutedEventArgs e) => InvalidateVisual();

    private void Editor_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is TextBox editor && _scrollViewer is null)
        {
            HookScrollViewer(editor);
        }

        InvalidateVisual();
    }

    private void HookScrollViewer(TextBox editor)
    {
        ScrollViewer? sv = FindVisualChild<ScrollViewer>(editor);
        if (ReferenceEquals(sv, _scrollViewer))
        {
            return;
        }

        UnhookScrollViewer();
        _scrollViewer = sv;
        if (_scrollViewer is not null)
        {
            _scrollViewer.ScrollChanged += ScrollViewer_ScrollChanged;
        }
    }

    private void UnhookScrollViewer()
    {
        if (_scrollViewer is not null)
        {
            _scrollViewer.ScrollChanged -= ScrollViewer_ScrollChanged;
            _scrollViewer = null;
        }
    }

    private void ScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e) => InvalidateVisual();

    public void Refresh()
    {
        if (TargetEditor is not null)
        {
            HookScrollViewer(TargetEditor);
            UpdateWidthForLineCount(CountLogicalLines(TargetEditor.Text));
        }

        InvalidateVisual();
    }

    private void UpdateWidthForLineCount(int lineCount)
    {
        _cachedLineCount = Math.Max(1, lineCount);
        int digits = _cachedLineCount switch
        {
            < 100 => 2,
            < 1000 => 3,
            < 10000 => 4,
            < 100000 => 5,
            _ => 6
        };

        double desired = Math.Max(38, (digits * 8.2) + 18);
        if (Math.Abs(Width - desired) > 0.5)
        {
            Width = desired;
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        dc.DrawRectangle(GutterBackground, null, new Rect(0, 0, width, height));
        dc.DrawLine(RightBorderPen, new Point(width - 0.5, 0), new Point(width - 0.5, height));

        TextBox? editor = TargetEditor;
        if (editor is null)
        {
            return;
        }

        if (_scrollViewer is null)
        {
            HookScrollViewer(editor);
        }

        string text = editor.Text ?? string.Empty;
        double fontSize = Math.Max(10, editor.FontSize - 1.0);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        int activeLine = GetLogicalLineNumber(text, Math.Clamp(editor.CaretIndex, 0, text.Length));
        int? errorLine = ErrorLine;

        if (text.Length == 0)
        {
            DrawLineNumber(dc, 1, editor.Padding.Top + 1, 18, width, fontSize, dpi, isActive: true, isError: errorLine == 1);
            return;
        }

        // Determine visible character range using editor's viewport line indices.
        int lineCount = editor.LineCount;
        int firstVisualLine = editor.GetFirstVisibleLineIndex();
        int lastVisualLine = editor.GetLastVisibleLineIndex();

        if (lineCount <= 0 || firstVisualLine < 0)
        {
            // TextBox hasn't finished measuring/laying out its lines yet; retry once after layout.
            if (!_pendingLayoutRetry)
            {
                _pendingLayoutRetry = true;
                Dispatcher.BeginInvoke(() =>
                {
                    _pendingLayoutRetry = false;
                    InvalidateVisual();
                }, DispatcherPriority.Loaded);
            }

            return;
        }

        firstVisualLine = Math.Clamp(firstVisualLine, 0, lineCount - 1);
        lastVisualLine = Math.Clamp(lastVisualLine < firstVisualLine ? firstVisualLine : lastVisualLine, firstVisualLine, lineCount - 1);

        int startChar = editor.GetCharacterIndexFromLineIndex(firstVisualLine);
        if (startChar < 0) startChar = 0;

        int endLineStart = editor.GetCharacterIndexFromLineIndex(lastVisualLine);
        int endLineLen = editor.GetLineLength(lastVisualLine);
        int endChar = endLineStart >= 0 ? Math.Min(text.Length, endLineStart + Math.Max(0, endLineLen)) : text.Length;

        // Walk back to the start of the logical line containing startChar.
        int logicalStart = startChar;
        while (logicalStart > 0 && text[logicalStart - 1] != '\n')
        {
            logicalStart--;
        }

        int logicalLineNum = GetLogicalLineNumber(text, logicalStart);
        int pos = logicalStart;

        while (pos <= endChar)
        {
            Rect charRect = editor.GetRectFromCharacterIndex(pos, trailingEdge: false);
            if (!charRect.IsEmpty && charRect.Bottom >= -4 && charRect.Top <= height + 4)
            {
                double rowHeight = charRect.Height > 0 ? charRect.Height : fontSize + 5;
                DrawLineNumber(
                    dc,
                    logicalLineNum,
                    charRect.Top,
                    rowHeight,
                    width,
                    fontSize,
                    dpi,
                    isActive: logicalLineNum == activeLine,
                    isError: errorLine == logicalLineNum);
            }

            int nextNewline = text.IndexOf('\n', pos);
            if (nextNewline < 0 || nextNewline >= text.Length)
            {
                break;
            }

            pos = nextNewline + 1;
            logicalLineNum++;
        }
    }

    private static void DrawLineNumber(
        DrawingContext dc,
        int lineNumber,
        double top,
        double rowHeight,
        double gutterWidth,
        double fontSize,
        double dpi,
        bool isActive,
        bool isError)
    {
        if (isError)
        {
            dc.DrawRectangle(ErrorRowBgBrush, null, new Rect(0, top, gutterWidth - 1, rowHeight));
        }

        Brush fg = isError ? ErrorNumberBrush : isActive ? ActiveNumberBrush : NormalNumberBrush;
        Typeface face = isError || isActive ? MonoBoldTypeface : MonoTypeface;

        var ft = new FormattedText(
            lineNumber.ToString(CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            face,
            fontSize,
            fg,
            dpi);

        double x = Math.Max(4, gutterWidth - ft.Width - 9);
        double y = top + Math.Max(0, (rowHeight - ft.Height) / 2.0);
        dc.DrawText(ft, new Point(x, y));
    }

    private static int CountLogicalLines(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 1;
        }

        int lines = 1;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                lines++;
            }
        }

        return lines;
    }

    private static int GetLogicalLineNumber(string text, int charIndex)
    {
        int line = 1;
        int limit = Math.Min(charIndex, text.Length);
        for (int i = 0; i < limit; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    private static T? FindVisualChild<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            T? nested = FindVisualChild<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var bsh = new SolidColorBrush(Color.FromRgb(r, g, b));
        bsh.Freeze();
        return bsh;
    }

    private static Pen CreateFrozenPen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }
}

public static class CodeEditorNavigation
{
    /// <summary>
    /// Moves caret to the given 1-based logical line & column in a TextBox, selects the line cleanly, and scrolls it into view.
    /// </summary>
    public static void JumpToLineColumn(TextBox editor, int lineNumber, int columnNumber = 1)
    {
        string text = editor.Text ?? string.Empty;
        if (text.Length == 0)
        {
            editor.Focus();
            return;
        }

        int targetLine = Math.Max(1, lineNumber);
        int currentLine = 1;
        int lineStart = 0;

        for (int i = 0; i < text.Length && currentLine < targetLine; i++)
        {
            if (text[i] == '\n')
            {
                currentLine++;
                lineStart = i + 1;
            }
        }

        int lineEnd = text.IndexOf('\n', lineStart);
        if (lineEnd < 0)
        {
            lineEnd = text.Length;
        }
        else if (lineEnd > lineStart && text[lineEnd - 1] == '\r')
        {
            lineEnd--;
        }

        int lineLength = Math.Max(0, lineEnd - lineStart);
        int colOffset = Math.Clamp(columnNumber - 1, 0, lineLength);
        int caretPos = Math.Clamp(lineStart + colOffset, 0, text.Length);

        editor.Focus();
        if (lineLength > 0)
        {
            // Highlight from error column to end of line (or whole line if column is at end)
            int selStart = colOffset < lineLength ? caretPos : lineStart;
            int selLen = Math.Max(1, lineEnd - selStart);
            editor.Select(selStart, Math.Min(selLen, text.Length - selStart));
        }
        else
        {
            editor.CaretIndex = caretPos;
        }

        int visualLine = editor.GetLineIndexFromCharacterIndex(caretPos);
        if (visualLine >= 0 && visualLine < editor.LineCount)
        {
            editor.ScrollToLine(visualLine);
        }
    }

    /// <summary>
    /// Enables Ctrl + MouseWheel font-size zooming (9–30 DIP) on a TextBox editor
    /// and synchronizes an optional LineNumberGutter immediately.
    /// </summary>
    public static void EnableCtrlWheelZoom(TextBox editor, LineNumberGutter? gutter = null, double minSize = 9.0, double maxSize = 30.0)
    {
        editor.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control)
            {
                return;
            }

            e.Handled = true;
            double step = e.Delta > 0 ? 1.0 : -1.0;
            double next = Math.Clamp(editor.FontSize + step, minSize, maxSize);
            if (Math.Abs(next - editor.FontSize) > 0.05)
            {
                editor.FontSize = next;
                gutter?.Dispatcher.BeginInvoke(gutter.Refresh, DispatcherPriority.Render);
            }
        };
    }
}

