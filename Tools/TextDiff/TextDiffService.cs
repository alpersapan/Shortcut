using System.Text;
using Shortcut.Core;
using Shortcut.Tools.XmlViewer;

namespace Shortcut.Tools.TextDiff;

public enum DiffLineKind
{
    Unchanged,
    Added,
    Removed,
    Modified,
    CollapsedSeparator
}

public sealed record DiffOptions(
    bool IgnoreWhitespace = false,
    bool IgnoreCase = false,
    bool OnlyDifferences = false);

public sealed record DiffInlineSpan(string Text, bool IsHighlighted);

public sealed class SideBySideDiffRow
{
    public DiffLineKind Kind { get; init; }
    public int? LeftLineNumber { get; init; }
    public int? RightLineNumber { get; init; }
    public string LeftText { get; init; } = string.Empty;
    public string RightText { get; init; } = string.Empty;
    public IReadOnlyList<DiffInlineSpan> LeftSpans { get; init; } = [];
    public IReadOnlyList<DiffInlineSpan> RightSpans { get; init; } = [];
    public string SeparatorText { get; init; } = string.Empty;

    public string LeftLineLabel => LeftLineNumber?.ToString() ?? string.Empty;
    public string RightLineLabel => RightLineNumber?.ToString() ?? string.Empty;
    public bool IsSeparator => Kind == DiffLineKind.CollapsedSeparator;
    public bool IsChanged => Kind is DiffLineKind.Added or DiffLineKind.Removed or DiffLineKind.Modified;
    public bool IsLeftRemoved => Kind is DiffLineKind.Removed or DiffLineKind.Modified;
    public bool IsRightAdded => Kind is DiffLineKind.Added or DiffLineKind.Modified;
    public bool IsLeftEmptyFiller => Kind == DiffLineKind.Added;
    public bool IsRightEmptyFiller => Kind == DiffLineKind.Removed;
}

public sealed class UnifiedDiffRow
{
    public DiffLineKind Kind { get; init; }
    public int? LeftLineNumber { get; init; }
    public int? RightLineNumber { get; init; }
    public string Prefix { get; init; } = " ";
    public string Text { get; init; } = string.Empty;
    public IReadOnlyList<DiffInlineSpan> Spans { get; init; } = [];
    public string SeparatorText { get; init; } = string.Empty;

    public string LeftLineLabel => LeftLineNumber?.ToString() ?? string.Empty;
    public string RightLineLabel => RightLineNumber?.ToString() ?? string.Empty;
    public bool IsSeparator => Kind == DiffLineKind.CollapsedSeparator;
    public bool IsAdded => Kind == DiffLineKind.Added;
    public bool IsRemoved => Kind == DiffLineKind.Removed;
}

public sealed record DiffResult(
    IReadOnlyList<SideBySideDiffRow> SideBySideRows,
    IReadOnlyList<UnifiedDiffRow> UnifiedRows,
    int AddedCount,
    int RemovedCount,
    int ModifiedCount,
    int UnchangedCount,
    bool IsEmpty)
{
    public int TotalChanges => AddedCount + RemovedCount + ModifiedCount;
    public bool AreIdentical => !IsEmpty && TotalChanges == 0;
}

public static class TextDiffService
{
    private const int MaxLcsMatrixCells = 4_000_000;

    public static DiffResult Compute(string? leftRaw, string? rightRaw, DiffOptions? options = null)
    {
        options ??= new DiffOptions();
        bool leftEmpty = string.IsNullOrEmpty(leftRaw);
        bool rightEmpty = string.IsNullOrEmpty(rightRaw);

        if (leftEmpty && rightEmpty)
        {
            return new DiffResult([], [], 0, 0, 0, 0, IsEmpty: true);
        }

        string[] leftLines = SplitLines(leftRaw ?? string.Empty);
        string[] rightLines = SplitLines(rightRaw ?? string.Empty);

        string[] leftNorm = new string[leftLines.Length];
        for (int i = 0; i < leftLines.Length; i++)
        {
            leftNorm[i] = NormalizeForCompare(leftLines[i], options);
        }

        string[] rightNorm = new string[rightLines.Length];
        for (int i = 0; i < rightLines.Length; i++)
        {
            rightNorm[i] = NormalizeForCompare(rightLines[i], options);
        }

        List<RawEditOp> ops = ComputeLineOps(leftLines, rightLines, leftNorm, rightNorm);

        var fullSideRows = new List<SideBySideDiffRow>();
        var fullUnifiedRows = new List<UnifiedDiffRow>();

        int added = 0;
        int removed = 0;
        int modified = 0;
        int unchanged = 0;

        int idx = 0;
        while (idx < ops.Count)
        {
            if (ops[idx].Kind == RawOpKind.Equal)
            {
                RawEditOp eq = ops[idx];
                unchanged++;
                fullSideRows.Add(new SideBySideDiffRow
                {
                    Kind = DiffLineKind.Unchanged,
                    LeftLineNumber = eq.LeftIndex + 1,
                    RightLineNumber = eq.RightIndex + 1,
                    LeftText = eq.LeftText,
                    RightText = eq.RightText,
                    LeftSpans = [new DiffInlineSpan(eq.LeftText, false)],
                    RightSpans = [new DiffInlineSpan(eq.RightText, false)]
                });
                fullUnifiedRows.Add(new UnifiedDiffRow
                {
                    Kind = DiffLineKind.Unchanged,
                    LeftLineNumber = eq.LeftIndex + 1,
                    RightLineNumber = eq.RightIndex + 1,
                    Prefix = " ",
                    Text = eq.RightText,
                    Spans = [new DiffInlineSpan(eq.RightText, false)]
                });
                idx++;
                continue;
            }

            // Collect contiguous non-equal hunk of removes and adds to pair Modified lines cleanly.
            var removedChunk = new List<RawEditOp>();
            var addedChunk = new List<RawEditOp>();

            while (idx < ops.Count && ops[idx].Kind != RawOpKind.Equal)
            {
                if (ops[idx].Kind == RawOpKind.Remove)
                {
                    removedChunk.Add(ops[idx]);
                }
                else
                {
                    addedChunk.Add(ops[idx]);
                }

                idx++;
            }

            int pairedCount = Math.Min(removedChunk.Count, addedChunk.Count);
            for (int p = 0; p < pairedCount; p++)
            {
                RawEditOp r = removedChunk[p];
                RawEditOp a = addedChunk[p];
                modified++;

                (IReadOnlyList<DiffInlineSpan> leftSpans, IReadOnlyList<DiffInlineSpan> rightSpans) =
                    BuildInlineDiffSpans(r.LeftText, a.RightText, options.IgnoreCase);

                fullSideRows.Add(new SideBySideDiffRow
                {
                    Kind = DiffLineKind.Modified,
                    LeftLineNumber = r.LeftIndex + 1,
                    RightLineNumber = a.RightIndex + 1,
                    LeftText = r.LeftText,
                    RightText = a.RightText,
                    LeftSpans = leftSpans,
                    RightSpans = rightSpans
                });

                fullUnifiedRows.Add(new UnifiedDiffRow
                {
                    Kind = DiffLineKind.Removed,
                    LeftLineNumber = r.LeftIndex + 1,
                    RightLineNumber = null,
                    Prefix = "-",
                    Text = r.LeftText,
                    Spans = leftSpans
                });

                fullUnifiedRows.Add(new UnifiedDiffRow
                {
                    Kind = DiffLineKind.Added,
                    LeftLineNumber = null,
                    RightLineNumber = a.RightIndex + 1,
                    Prefix = "+",
                    Text = a.RightText,
                    Spans = rightSpans
                });
            }

            for (int rIdx = pairedCount; rIdx < removedChunk.Count; rIdx++)
            {
                RawEditOp r = removedChunk[rIdx];
                removed++;
                var spans = new[] { new DiffInlineSpan(r.LeftText, false) };
                fullSideRows.Add(new SideBySideDiffRow
                {
                    Kind = DiffLineKind.Removed,
                    LeftLineNumber = r.LeftIndex + 1,
                    RightLineNumber = null,
                    LeftText = r.LeftText,
                    LeftSpans = spans
                });
                fullUnifiedRows.Add(new UnifiedDiffRow
                {
                    Kind = DiffLineKind.Removed,
                    LeftLineNumber = r.LeftIndex + 1,
                    RightLineNumber = null,
                    Prefix = "-",
                    Text = r.LeftText,
                    Spans = spans
                });
            }

            for (int aIdx = pairedCount; aIdx < addedChunk.Count; aIdx++)
            {
                RawEditOp a = addedChunk[aIdx];
                added++;
                var spans = new[] { new DiffInlineSpan(a.RightText, false) };
                fullSideRows.Add(new SideBySideDiffRow
                {
                    Kind = DiffLineKind.Added,
                    LeftLineNumber = null,
                    RightLineNumber = a.RightIndex + 1,
                    RightText = a.RightText,
                    RightSpans = spans
                });
                fullUnifiedRows.Add(new UnifiedDiffRow
                {
                    Kind = DiffLineKind.Added,
                    LeftLineNumber = null,
                    RightLineNumber = a.RightIndex + 1,
                    Prefix = "+",
                    Text = a.RightText,
                    Spans = spans
                });
            }
        }

        IReadOnlyList<SideBySideDiffRow> finalSide = options.OnlyDifferences
            ? FilterSideBySideWithContext(fullSideRows, contextLines: 1)
            : fullSideRows;

        IReadOnlyList<UnifiedDiffRow> finalUnified = options.OnlyDifferences
            ? FilterUnifiedWithContext(fullUnifiedRows, contextLines: 1)
            : fullUnifiedRows;

        return new DiffResult(
            SideBySideRows: finalSide,
            UnifiedRows: finalUnified,
            AddedCount: added,
            RemovedCount: removed,
            ModifiedCount: modified,
            UnchangedCount: unchanged,
            IsEmpty: false);
    }

    public static string ToUnifiedDiffText(DiffResult result)
    {
        var sb = new StringBuilder();
        sb.AppendLine("--- Orijinal");
        sb.AppendLine("+++ Yeni");

        foreach (UnifiedDiffRow row in result.UnifiedRows)
        {
            if (row.IsSeparator)
            {
                sb.AppendLine($"@@ {row.SeparatorText} @@");
                continue;
            }

            sb.Append(row.Prefix);
            sb.AppendLine(row.Text);
        }

        return sb.ToString().TrimEnd();
    }

    public static bool TryAutoFormatStructured(string rawText, out string formatted, out string formatKind)
    {
        formatted = rawText;
        formatKind = string.Empty;

        if (string.IsNullOrWhiteSpace(rawText))
        {
            return false;
        }

        if (DataFormatConverter.LooksLikeValidJson(rawText))
        {
            try
            {
                formatted = DataFormatConverter.SortJsonKeys(rawText);
                formatKind = "JSON";
                return true;
            }
            catch
            {
                return false;
            }
        }

        if (DataFormatConverter.LooksLikeValidXml(rawText))
        {
            try
            {
                formatted = XmlViewerService.FormatPretty(rawText);
                formatKind = "XML";
                return true;
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    private static List<SideBySideDiffRow> FilterSideBySideWithContext(List<SideBySideDiffRow> rows, int contextLines)
    {
        bool[] keep = ComputeKeepMask(rows.Count, i => rows[i].IsChanged, contextLines);
        var output = new List<SideBySideDiffRow>();

        int i = 0;
        while (i < rows.Count)
        {
            if (keep[i])
            {
                output.Add(rows[i]);
                i++;
                continue;
            }

            int hidden = 0;
            while (i < rows.Count && !keep[i])
            {
                hidden++;
                i++;
            }

            output.Add(new SideBySideDiffRow
            {
                Kind = DiffLineKind.CollapsedSeparator,
                SeparatorText = $"··· {hidden} aynı satır gizlendi ···"
            });
        }

        return output;
    }

    private static List<UnifiedDiffRow> FilterUnifiedWithContext(List<UnifiedDiffRow> rows, int contextLines)
    {
        bool[] keep = ComputeKeepMask(rows.Count, i => rows[i].Kind != DiffLineKind.Unchanged, contextLines);
        var output = new List<UnifiedDiffRow>();

        int i = 0;
        while (i < rows.Count)
        {
            if (keep[i])
            {
                output.Add(rows[i]);
                i++;
                continue;
            }

            int hidden = 0;
            while (i < rows.Count && !keep[i])
            {
                hidden++;
                i++;
            }

            output.Add(new UnifiedDiffRow
            {
                Kind = DiffLineKind.CollapsedSeparator,
                SeparatorText = $"··· {hidden} aynı satır gizlendi ···"
            });
        }

        return output;
    }

    private static bool[] ComputeKeepMask(int count, Func<int, bool> isChange, int contextLines)
    {
        bool[] keep = new bool[count];
        for (int i = 0; i < count; i++)
        {
            if (!isChange(i))
            {
                continue;
            }

            int from = Math.Max(0, i - contextLines);
            int to = Math.Min(count - 1, i + contextLines);
            for (int k = from; k <= to; k++)
            {
                keep[k] = true;
            }
        }

        return keep;
    }

    private static string[] SplitLines(string text)
    {
        if (text.Length == 0)
        {
            return [];
        }

        return text.Replace("\r\n", "\n", StringComparison.Ordinal)
                   .Replace('\r', '\n')
                   .Split('\n');
    }

    private static string NormalizeForCompare(string line, DiffOptions options)
    {
        string value = line;
        if (options.IgnoreWhitespace)
        {
            value = CollapseWhitespace(value);
        }

        if (options.IgnoreCase)
        {
            value = value.ToLowerInvariant();
        }

        return value;
    }

    private static string CollapseWhitespace(string input)
    {
        var sb = new StringBuilder(input.Length);
        bool inSpace = false;
        foreach (char c in input.Trim())
        {
            if (char.IsWhiteSpace(c))
            {
                if (!inSpace)
                {
                    sb.Append(' ');
                    inSpace = true;
                }
            }
            else
            {
                sb.Append(c);
                inSpace = false;
            }
        }

        return sb.ToString();
    }

    private enum RawOpKind { Equal, Remove, Add }
    private readonly record struct RawEditOp(RawOpKind Kind, int LeftIndex, int RightIndex, string LeftText, string RightText);

    private static List<RawEditOp> ComputeLineOps(
        string[] leftRaw,
        string[] rightRaw,
        string[] leftNorm,
        string[] rightNorm)
    {
        int n = leftNorm.Length;
        int m = rightNorm.Length;

        // Trim common prefix & suffix in O(N) before running LCS!
        int prefix = 0;
        while (prefix < n && prefix < m && string.Equals(leftNorm[prefix], rightNorm[prefix], StringComparison.Ordinal))
        {
            prefix++;
        }

        int suffix = 0;
        while (suffix < (n - prefix) && suffix < (m - prefix) &&
               string.Equals(leftNorm[n - 1 - suffix], rightNorm[m - 1 - suffix], StringComparison.Ordinal))
        {
            suffix++;
        }

        var ops = new List<RawEditOp>(Math.Max(n, m));
        for (int i = 0; i < prefix; i++)
        {
            ops.Add(new RawEditOp(RawOpKind.Equal, i, i, leftRaw[i], rightRaw[i]));
        }

        int midN = n - prefix - suffix;
        int midM = m - prefix - suffix;

        if (midN > 0 && midM > 0)
        {
            long cells = (long)(midN + 1) * (midM + 1);
            if (cells <= MaxLcsMatrixCells)
            {
                AppendLcsDiff(ops, leftRaw, rightRaw, leftNorm, rightNorm, prefix, midN, midM);
            }
            else
            {
                AppendLargeFallbackDiff(ops, leftRaw, rightRaw, leftNorm, rightNorm, prefix, midN, midM);
            }
        }
        else if (midN > 0)
        {
            for (int i = 0; i < midN; i++)
            {
                int li = prefix + i;
                ops.Add(new RawEditOp(RawOpKind.Remove, li, -1, leftRaw[li], string.Empty));
            }
        }
        else if (midM > 0)
        {
            for (int j = 0; j < midM; j++)
            {
                int rj = prefix + j;
                ops.Add(new RawEditOp(RawOpKind.Add, -1, rj, string.Empty, rightRaw[rj]));
            }
        }

        for (int s = 0; s < suffix; s++)
        {
            int li = n - suffix + s;
            int rj = m - suffix + s;
            ops.Add(new RawEditOp(RawOpKind.Equal, li, rj, leftRaw[li], rightRaw[rj]));
        }

        return ops;
    }

    private static void AppendLcsDiff(
        List<RawEditOp> ops,
        string[] leftRaw,
        string[] rightRaw,
        string[] leftNorm,
        string[] rightNorm,
        int offset,
        int midN,
        int midM)
    {
        int cols = midM + 1;
        int[] dp = new int[(midN + 1) * cols];

        for (int i = midN - 1; i >= 0; i--)
        {
            int rowBase = i * cols;
            int nextRowBase = (i + 1) * cols;
            string lLine = leftNorm[offset + i];

            for (int j = midM - 1; j >= 0; j--)
            {
                if (string.Equals(lLine, rightNorm[offset + j], StringComparison.Ordinal))
                {
                    dp[rowBase + j] = dp[nextRowBase + j + 1] + 1;
                }
                else
                {
                    int down = dp[nextRowBase + j];
                    int right = dp[rowBase + j + 1];
                    dp[rowBase + j] = down >= right ? down : right;
                }
            }
        }

        int ai = 0;
        int bj = 0;
        while (ai < midN && bj < midM)
        {
            int li = offset + ai;
            int rj = offset + bj;
            if (string.Equals(leftNorm[li], rightNorm[rj], StringComparison.Ordinal))
            {
                ops.Add(new RawEditOp(RawOpKind.Equal, li, rj, leftRaw[li], rightRaw[rj]));
                ai++;
                bj++;
            }
            else if (dp[(ai + 1) * cols + bj] >= dp[ai * cols + bj + 1])
            {
                ops.Add(new RawEditOp(RawOpKind.Remove, li, -1, leftRaw[li], string.Empty));
                ai++;
            }
            else
            {
                ops.Add(new RawEditOp(RawOpKind.Add, -1, rj, string.Empty, rightRaw[rj]));
                bj++;
            }
        }

        while (ai < midN)
        {
            int li = offset + ai++;
            ops.Add(new RawEditOp(RawOpKind.Remove, li, -1, leftRaw[li], string.Empty));
        }

        while (bj < midM)
        {
            int rj = offset + bj++;
            ops.Add(new RawEditOp(RawOpKind.Add, -1, rj, string.Empty, rightRaw[rj]));
        }
    }

    private static void AppendLargeFallbackDiff(
        List<RawEditOp> ops,
        string[] leftRaw,
        string[] rightRaw,
        string[] leftNorm,
        string[] rightNorm,
        int offset,
        int midN,
        int midM)
    {
        // Fast line-sync heuristic for very large files (>2000 differing lines on each side).
        int ai = 0;
        int bj = 0;
        const int lookahead = 40;

        while (ai < midN && bj < midM)
        {
            int li = offset + ai;
            int rj = offset + bj;

            if (string.Equals(leftNorm[li], rightNorm[rj], StringComparison.Ordinal))
            {
                ops.Add(new RawEditOp(RawOpKind.Equal, li, rj, leftRaw[li], rightRaw[rj]));
                ai++;
                bj++;
                continue;
            }

            int foundRight = -1;
            int maxR = Math.Min(midM, bj + lookahead);
            for (int k = bj + 1; k < maxR; k++)
            {
                if (string.Equals(leftNorm[li], rightNorm[offset + k], StringComparison.Ordinal))
                {
                    foundRight = k;
                    break;
                }
            }

            int foundLeft = -1;
            int maxL = Math.Min(midN, ai + lookahead);
            for (int k = ai + 1; k < maxL; k++)
            {
                if (string.Equals(leftNorm[offset + k], rightNorm[rj], StringComparison.Ordinal))
                {
                    foundLeft = k;
                    break;
                }
            }

            if (foundRight >= 0 && (foundLeft < 0 || (foundRight - bj) <= (foundLeft - ai)))
            {
                while (bj < foundRight)
                {
                    int curR = offset + bj++;
                    ops.Add(new RawEditOp(RawOpKind.Add, -1, curR, string.Empty, rightRaw[curR]));
                }
            }
            else if (foundLeft >= 0)
            {
                while (ai < foundLeft)
                {
                    int curL = offset + ai++;
                    ops.Add(new RawEditOp(RawOpKind.Remove, curL, -1, leftRaw[curL], string.Empty));
                }
            }
            else
            {
                ops.Add(new RawEditOp(RawOpKind.Remove, li, -1, leftRaw[li], string.Empty));
                ops.Add(new RawEditOp(RawOpKind.Add, -1, rj, string.Empty, rightRaw[rj]));
                ai++;
                bj++;
            }
        }

        while (ai < midN)
        {
            int li = offset + ai++;
            ops.Add(new RawEditOp(RawOpKind.Remove, li, -1, leftRaw[li], string.Empty));
        }

        while (bj < midM)
        {
            int rj = offset + bj++;
            ops.Add(new RawEditOp(RawOpKind.Add, -1, rj, string.Empty, rightRaw[rj]));
        }
    }

    private static (IReadOnlyList<DiffInlineSpan> Left, IReadOnlyList<DiffInlineSpan> Right) BuildInlineDiffSpans(
        string left,
        string right,
        bool ignoreCase)
    {
        if (left.Length == 0 && right.Length == 0)
        {
            return ([], []);
        }

        StringComparison cmp = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        int prefix = 0;
        int minLen = Math.Min(left.Length, right.Length);
        while (prefix < minLen && string.Equals(left[prefix].ToString(), right[prefix].ToString(), cmp))
        {
            prefix++;
        }

        int suffix = 0;
        int maxSuffix = minLen - prefix;
        while (suffix < maxSuffix &&
               string.Equals(left[left.Length - 1 - suffix].ToString(), right[right.Length - 1 - suffix].ToString(), cmp))
        {
            suffix++;
        }

        var leftSpans = new List<DiffInlineSpan>(3);
        if (prefix > 0) leftSpans.Add(new DiffInlineSpan(left[..prefix], false));
        int leftMidLen = left.Length - prefix - suffix;
        if (leftMidLen > 0) leftSpans.Add(new DiffInlineSpan(left.Substring(prefix, leftMidLen), true));
        if (suffix > 0) leftSpans.Add(new DiffInlineSpan(left[^suffix..], false));

        var rightSpans = new List<DiffInlineSpan>(3);
        if (prefix > 0) rightSpans.Add(new DiffInlineSpan(right[..prefix], false));
        int rightMidLen = right.Length - prefix - suffix;
        if (rightMidLen > 0) rightSpans.Add(new DiffInlineSpan(right.Substring(prefix, rightMidLen), true));
        if (suffix > 0) rightSpans.Add(new DiffInlineSpan(right[^suffix..], false));

        return (leftSpans, rightSpans);
    }
}

