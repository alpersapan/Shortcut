using System.Collections.ObjectModel;
using System.Text;

namespace Shortcut.Tools.HtmlViewer;

public sealed record HtmlParseResult(
    bool IsEmpty,
    IReadOnlyList<HtmlTreeNode> RootNodes,
    int ElementCount,
    int AttributeCount,
    IReadOnlyList<string> Warnings,
    int? FirstWarningLine = null);

public static class HtmlViewerService
{
    private static readonly HashSet<string> VoidElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "area", "base", "br", "col", "embed", "hr", "img",
        "input", "link", "meta", "param", "source", "track", "wbr"
    };

    private static readonly HashSet<string> RawTextElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style"
    };

    private static readonly HashSet<string> PreserveWhitespaceElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "pre", "code", "textarea", "script", "style"
    };

    public static HtmlParseResult Parse(string? rawHtml)
    {
        if (string.IsNullOrWhiteSpace(rawHtml))
        {
            return new HtmlParseResult(true, [], 0, 0, []);
        }

        var rootNodes = new List<HtmlTreeNode>();
        var stack = new Stack<HtmlTreeNode>();
        var stackLines = new Dictionary<HtmlTreeNode, int>(ReferenceEqualityComparer.Instance);
        var warnings = new List<string>();
        int? firstWarningLine = null;
        int elementCount = 0;
        int attributeCount = 0;

        void AddWarning(string message, int charIndex)
        {
            firstWarningLine ??= GetLineNumberAt(rawHtml, charIndex);
            warnings.Add(message);
        }

        int i = 0;
        int len = rawHtml.Length;

        while (i < len)
        {
            if (rawHtml[i] == '<')
            {
                // Comment: <!-- ... -->
                if (StartsWithOrdinal(rawHtml, i, "<!--"))
                {
                    int endComment = rawHtml.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    string commentBody;
                    if (endComment >= 0)
                    {
                        commentBody = rawHtml.Substring(i + 4, endComment - (i + 4)).Trim();
                        i = endComment + 3;
                    }
                    else
                    {
                        commentBody = rawHtml[(i + 4)..].Trim();
                        AddWarning("Kapatılmamış HTML yorumu (<!--).", i);
                        i = len;
                    }

                    var commentNode = new HtmlTreeNode
                    {
                        Kind = HtmlTreeNodeKind.Comment,
                        Name = "<!-- -->",
                        Value = commentBody,
                        RawHtml = $"<!-- {commentBody} -->",
                        IsExpanded = false
                    };
                    AddNode(rootNodes, stack, commentNode);
                    continue;
                }

                // Doctype: <!DOCTYPE ...>
                if (StartsWithOrdinalIgnoreCase(rawHtml, i, "<!DOCTYPE"))
                {
                    int endDoc = rawHtml.IndexOf('>', i + 9);
                    string rawDoc;
                    string docValue;
                    if (endDoc >= 0)
                    {
                        rawDoc = rawHtml.Substring(i, endDoc - i + 1);
                        docValue = rawHtml.Substring(i + 9, endDoc - (i + 9)).Trim();
                        i = endDoc + 1;
                    }
                    else
                    {
                        rawDoc = rawHtml[i..];
                        docValue = rawHtml[(i + 9)..].Trim();
                        i = len;
                    }

                    var docNode = new HtmlTreeNode
                    {
                        Kind = HtmlTreeNodeKind.Doctype,
                        Name = "!DOCTYPE",
                        Value = docValue,
                        RawHtml = rawDoc,
                        IsExpanded = false
                    };
                    AddNode(rootNodes, stack, docNode);
                    continue;
                }

                // Closing tag: </tag>
                if (i + 1 < len && rawHtml[i + 1] == '/')
                {
                    int endClose = rawHtml.IndexOf('>', i + 2);
                    string closeName;
                    if (endClose >= 0)
                    {
                        closeName = rawHtml.Substring(i + 2, endClose - (i + 2)).Trim();
                        i = endClose + 1;
                    }
                    else
                    {
                        closeName = rawHtml[(i + 2)..].Trim();
                        i = len;
                    }

                    if (closeName.Length == 0)
                    {
                        continue;
                    }

                    int warningCountBefore = warnings.Count;
                    if (!TryCloseTag(stack, closeName, warnings))
                    {
                        AddWarning($"Eşleşmeyen kapanış etiketi: </{closeName}>", i);
                    }
                    else if (warnings.Count > warningCountBefore && firstWarningLine is null)
                    {
                        firstWarningLine = GetLineNumberAt(rawHtml, i);
                    }

                    continue;
                }

                // Opening tag: <tag attr="val" ...>
                if (i + 1 < len && IsTagNameStart(rawHtml[i + 1]))
                {
                    int pos = i + 1;
                    int nameStart = pos;
                    while (pos < len && IsTagNameChar(rawHtml[pos]))
                    {
                        pos++;
                    }

                    string tagName = rawHtml.Substring(nameStart, pos - nameStart);
                    var attributes = ParseAttributes(rawHtml, ref pos, out bool selfClosing);
                    attributeCount += attributes.Count;

                    if (pos < len && rawHtml[pos] == '>')
                    {
                        pos++;
                    }
                    else
                    {
                        AddWarning($"Etiket düzgün kapatılmamış: <{tagName}>", i);
                    }

                    int openTagOffset = i;
                    i = pos;
                    elementCount++;

                    bool isVoid = selfClosing || VoidElements.Contains(tagName);
                    var elementNode = new HtmlTreeNode
                    {
                        Kind = HtmlTreeNodeKind.Element,
                        Name = tagName,
                        IsVoidElement = VoidElements.Contains(tagName),
                        Attributes = attributes,
                        IsExpanded = stack.Count < 3
                    };

                    AddNode(rootNodes, stack, elementNode);

                    // Handle raw-text elements (<script>, <style>) without tokenizing inside.
                    if (!isVoid && RawTextElements.Contains(tagName))
                    {
                        string closeToken = $"</{tagName}";
                        int closeIdx = FindClosingTagIgnoreCase(rawHtml, i, closeToken);
                        string innerRaw;
                        if (closeIdx >= 0)
                        {
                            innerRaw = rawHtml.Substring(i, closeIdx - i).Trim();
                            int endTagIdx = rawHtml.IndexOf('>', closeIdx + closeToken.Length);
                            i = endTagIdx >= 0 ? endTagIdx + 1 : len;
                        }
                        else
                        {
                            innerRaw = rawHtml[i..].Trim();
                            AddWarning($"Kapatılmamış etiket: <{tagName}>", openTagOffset);
                            i = len;
                        }

                        if (!string.IsNullOrEmpty(innerRaw))
                        {
                            elementNode.Value = innerRaw;
                        }
                    }
                    else if (!isVoid)
                    {
                        stackLines[elementNode] = GetLineNumberAt(rawHtml, openTagOffset);
                        stack.Push(elementNode);
                    }

                    continue;
                }
            }

            // Text content until next '<'
            int nextTag = rawHtml.IndexOf('<', i);
            if (nextTag == i)
            {
                // Stray '<' not starting a valid tag; consume as text
                nextTag = rawHtml.IndexOf('<', i + 1);
            }

            string rawText = nextTag >= 0
                ? rawHtml.Substring(i, nextTag - i)
                : rawHtml[i..];

            i = nextTag >= 0 ? nextTag : len;

            bool preserveWs = stack.Count > 0 && PreserveWhitespaceElements.Contains(stack.Peek().Name);
            string processedText = preserveWs ? rawText.Trim('\r', '\n') : CollapseWhitespace(rawText);

            if (string.IsNullOrEmpty(processedText))
            {
                continue;
            }

            if (stack.Count > 0)
            {
                HtmlTreeNode parent = stack.Peek();
                if (parent.Children.Count == 0 && string.IsNullOrEmpty(parent.Value))
                {
                    parent.Value = processedText;
                }
                else
                {
                    // Mixed content (element has both text and child elements)
                    if (!string.IsNullOrEmpty(parent.Value))
                    {
                        parent.Children.Insert(0, new HtmlTreeNode
                        {
                            Kind = HtmlTreeNodeKind.Text,
                            Name = "#text",
                            Value = parent.Value,
                            RawHtml = parent.Value,
                            IsExpanded = false
                        });
                        parent.Value = null;
                    }

                    parent.Children.Add(new HtmlTreeNode
                    {
                        Kind = HtmlTreeNodeKind.Text,
                        Name = "#text",
                        Value = processedText,
                        RawHtml = processedText,
                        IsExpanded = false
                    });
                }
            }
            else
            {
                rootNodes.Add(new HtmlTreeNode
                {
                    Kind = HtmlTreeNodeKind.Text,
                    Name = "#text",
                    Value = processedText,
                    RawHtml = processedText,
                    IsExpanded = false
                });
            }
        }

        while (stack.Count > 0)
        {
            HtmlTreeNode unclosed = stack.Pop();
            if (firstWarningLine is null && stackLines.TryGetValue(unclosed, out int line))
            {
                firstWarningLine = line;
            }

            warnings.Add($"Kapatılmamış etiket: <{unclosed.Name}>");
        }

        // Compute CSS selectors & formatted RawHtml for every node.
        FinalizeSubtrees(rootNodes, parentSelector: string.Empty);

        return new HtmlParseResult(
            IsEmpty: false,
            RootNodes: rootNodes,
            ElementCount: elementCount,
            AttributeCount: attributeCount,
            Warnings: warnings,
            FirstWarningLine: firstWarningLine);
    }

    private static int GetLineNumberAt(string text, int index)
    {
        int line = 1;
        int limit = Math.Clamp(index, 0, text.Length);
        for (int idx = 0; idx < limit; idx++)
        {
            if (text[idx] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    public static string FormatPretty(string rawHtml) =>
        HtmlBeautifier.Format(rawHtml);

    public static string Minify(string rawHtml) =>
        HtmlBeautifier.Minify(rawHtml);

    public static int ApplySearch(IReadOnlyList<HtmlTreeNode> roots, string? query)
    {
        if (roots.Count == 0)
        {
            return 0;
        }

        string trimmed = query?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            foreach (HtmlTreeNode root in roots)
            {
                ResetSearch(root);
            }

            return 0;
        }

        int matchCount = 0;
        foreach (HtmlTreeNode root in roots)
        {
            FilterNode(root, trimmed, ref matchCount);
        }

        return matchCount;
    }

    public static void SetExpandedRecursive(IEnumerable<HtmlTreeNode> nodes, bool isExpanded)
    {
        foreach (HtmlTreeNode node in nodes)
        {
            SetExpandedRecursive(node, isExpanded);
        }
    }

    public static void SetExpandedRecursive(HtmlTreeNode? node, bool isExpanded)
    {
        if (node is null)
        {
            return;
        }

        var stack = new Stack<HtmlTreeNode>();
        stack.Push(node);
        while (stack.Count > 0)
        {
            HtmlTreeNode current = stack.Pop();
            current.IsExpanded = isExpanded;
            foreach (HtmlTreeNode child in current.Children)
            {
                stack.Push(child);
            }
        }
    }

    private static void AddNode(List<HtmlTreeNode> rootNodes, Stack<HtmlTreeNode> stack, HtmlTreeNode node)
    {
        if (stack.Count > 0)
        {
            HtmlTreeNode parent = stack.Peek();
            // If parent previously held inline text and now receives a child node, promote text to child node.
            if (!string.IsNullOrEmpty(parent.Value))
            {
                parent.Children.Add(new HtmlTreeNode
                {
                    Kind = HtmlTreeNodeKind.Text,
                    Name = "#text",
                    Value = parent.Value,
                    RawHtml = parent.Value,
                    IsExpanded = false
                });
                parent.Value = null;
            }

            parent.Children.Add(node);
        }
        else
        {
            rootNodes.Add(node);
        }
    }

    private static bool TryCloseTag(Stack<HtmlTreeNode> stack, string closeName, List<string> warnings)
    {
        if (VoidElements.Contains(closeName))
        {
            return true;
        }

        // Check if matching open tag exists anywhere on stack.
        bool found = stack.Any(node => string.Equals(node.Name, closeName, StringComparison.OrdinalIgnoreCase));
        if (!found)
        {
            return false;
        }

        while (stack.Count > 0)
        {
            HtmlTreeNode popped = stack.Pop();
            if (string.Equals(popped.Name, closeName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            warnings.Add($"Kapatılmamış etiket: <{popped.Name}>");
        }

        return false;
    }

    private static List<HtmlAttributeItem> ParseAttributes(string html, ref int pos, out bool selfClosing)
    {
        var attributes = new List<HtmlAttributeItem>();
        selfClosing = false;
        int len = html.Length;

        while (pos < len)
        {
            SkipWhitespace(html, ref pos);
            if (pos >= len)
            {
                break;
            }

            if (html[pos] == '>')
            {
                break;
            }

            if (html[pos] == '/' && pos + 1 < len && html[pos + 1] == '>')
            {
                selfClosing = true;
                pos++;
                break;
            }

            if (html[pos] == '/')
            {
                pos++;
                continue;
            }

            int nameStart = pos;
            while (pos < len && !char.IsWhiteSpace(html[pos]) && html[pos] != '=' && html[pos] != '>' && html[pos] != '/')
            {
                pos++;
            }

            if (pos == nameStart)
            {
                pos++;
                continue;
            }

            string attrName = html.Substring(nameStart, pos - nameStart);
            SkipWhitespace(html, ref pos);

            if (pos < len && html[pos] == '=')
            {
                pos++;
                SkipWhitespace(html, ref pos);

                string attrValue;
                if (pos < len && (html[pos] == '"' || html[pos] == '\''))
                {
                    char quote = html[pos++];
                    int valStart = pos;
                    int valEnd = html.IndexOf(quote, pos);
                    if (valEnd >= 0)
                    {
                        attrValue = html.Substring(valStart, valEnd - valStart);
                        pos = valEnd + 1;
                    }
                    else
                    {
                        attrValue = html[valStart..];
                        pos = len;
                    }
                }
                else
                {
                    int valStart = pos;
                    while (pos < len &&
                           !char.IsWhiteSpace(html[pos]) &&
                           html[pos] != '>' &&
                           !(html[pos] == '/' && pos + 1 < len && html[pos + 1] == '>'))
                    {
                        pos++;
                    }

                    attrValue = html.Substring(valStart, pos - valStart);
                }

                attributes.Add(new HtmlAttributeItem(attrName, attrValue, IsBoolean: false));
            }
            else
            {
                attributes.Add(new HtmlAttributeItem(attrName, Value: null, IsBoolean: true));
            }
        }

        return attributes;
    }

    private static void FinalizeSubtrees(IList<HtmlTreeNode> rootSiblings, string parentSelector)
    {
        // Iterative BFS/DFS stack prevents StackOverflowException on deeply nested unclosed HTML tags.
        var work = new Stack<(IList<HtmlTreeNode> Siblings, string ParentSelector)>();
        work.Push((rootSiblings, parentSelector));

        while (work.Count > 0)
        {
            (IList<HtmlTreeNode> siblings, string currentParentSelector) = work.Pop();

            var tagTotals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (HtmlTreeNode node in siblings)
            {
                if (node.Kind == HtmlTreeNodeKind.Element)
                {
                    tagTotals[node.Name] = tagTotals.TryGetValue(node.Name, out int c) ? c + 1 : 1;
                }
            }

            var tagSeen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (HtmlTreeNode node in siblings)
            {
                if (node.Kind == HtmlTreeNodeKind.Element)
                {
                    tagSeen[node.Name] = tagSeen.TryGetValue(node.Name, out int s) ? s + 1 : 1;
                    string segment = BuildCssSegment(node, tagTotals[node.Name] > 1 ? tagSeen[node.Name] : null);
                    node.CssSelector = string.IsNullOrEmpty(currentParentSelector)
                        ? segment
                        : $"{currentParentSelector} > {segment}";

                    HtmlTreeNode captured = node;
                    node.RawHtmlFactory = () => SerializeNodeIterative(captured);

                    if (node.Children.Count > 0)
                    {
                        work.Push((node.Children, node.CssSelector));
                    }
                }
                else
                {
                    node.CssSelector = currentParentSelector;
                }
            }
        }
    }

    private static string BuildCssSegment(HtmlTreeNode node, int? nthOfType)
    {
        string name = node.Name.ToLowerInvariant();
        HtmlAttributeItem? idAttr = node.Attributes.FirstOrDefault(a =>
            string.Equals(a.Name, "id", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(a.Value));

        if (idAttr is not null)
        {
            return $"{name}#{idAttr.Value!.Trim()}";
        }

        if (nthOfType.HasValue)
        {
            return $"{name}:nth-of-type({nthOfType.Value})";
        }

        return name;
    }

    private static string SerializeNodeIterative(HtmlTreeNode root)
    {
        var sb = new StringBuilder();
        var stack = new Stack<(HtmlTreeNode Node, int Indent, bool IsClosing)>();
        stack.Push((root, 0, false));

        while (stack.Count > 0)
        {
            (HtmlTreeNode node, int indentLevel, bool isClosing) = stack.Pop();
            string indent = new(' ', Math.Min(indentLevel, 40) * 2);

            if (isClosing)
            {
                sb.Append(indent).Append("</").Append(node.Name).Append('>').AppendLine();
                continue;
            }

            switch (node.Kind)
            {
                case HtmlTreeNodeKind.Doctype:
                    sb.Append(indent).Append("<!DOCTYPE ").Append(node.Value).Append('>').AppendLine();
                    break;

                case HtmlTreeNodeKind.Comment:
                    sb.Append(indent).Append("<!-- ").Append(node.Value).Append(" -->").AppendLine();
                    break;

                case HtmlTreeNodeKind.Text:
                    sb.Append(indent).Append(node.Value).AppendLine();
                    break;

                case HtmlTreeNodeKind.Element:
                    sb.Append(indent).Append('<').Append(node.Name);
                    AppendAttributes(node.Attributes, sb);
                    sb.Append('>');

                    if (node.IsVoidElement && node.Children.Count == 0 && string.IsNullOrEmpty(node.Value))
                    {
                        sb.AppendLine();
                        break;
                    }

                    if (node.Children.Count == 0)
                    {
                        if (!string.IsNullOrEmpty(node.Value))
                        {
                            if (node.Value.Contains('\n'))
                            {
                                sb.AppendLine();
                                foreach (string line in node.Value.Split('\n'))
                                {
                                    sb.Append(indent).Append("  ").AppendLine(line.TrimEnd('\r'));
                                }

                                sb.Append(indent);
                            }
                            else
                            {
                                sb.Append(node.Value);
                            }
                        }

                        sb.Append("</").Append(node.Name).Append('>').AppendLine();
                        break;
                    }

                    sb.AppendLine();
                    stack.Push((node, indentLevel, true));
                    for (int idx = node.Children.Count - 1; idx >= 0; idx--)
                    {
                        stack.Push((node.Children[idx], indentLevel + 1, false));
                    }

                    break;
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static void AppendAttributes(IReadOnlyList<HtmlAttributeItem> attributes, StringBuilder sb)
    {
        foreach (HtmlAttributeItem attr in attributes)
        {
            sb.Append(' ').Append(attr.Name);
            if (!attr.IsBoolean && attr.Value is not null)
            {
                string escaped = attr.Value.Replace("\"", "&quot;");
                sb.Append("=\"").Append(escaped).Append('"');
            }
        }
    }

    private static void ResetSearch(HtmlTreeNode root)
    {
        var stack = new Stack<HtmlTreeNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            HtmlTreeNode node = stack.Pop();
            node.IsMatch = false;
            node.IsVisible = true;
            foreach (HtmlTreeNode child in node.Children)
            {
                stack.Push(child);
            }
        }
    }

    private static bool FilterNode(HtmlTreeNode root, string query, ref int matchCount)
    {
        // Iterative post-order traversal prevents StackOverflowException on deeply nested DOMs.
        var order = new List<HtmlTreeNode>();
        var stack = new Stack<HtmlTreeNode>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            HtmlTreeNode current = stack.Pop();
            order.Add(current);
            foreach (HtmlTreeNode child in current.Children)
            {
                stack.Push(child);
            }
        }

        for (int i = order.Count - 1; i >= 0; i--)
        {
            HtmlTreeNode node = order[i];
            bool selfMatches = NodeMatches(node, query);
            if (selfMatches)
            {
                matchCount++;
            }

            bool anyChildMatches = false;
            foreach (HtmlTreeNode child in node.Children)
            {
                if (child.IsVisible)
                {
                    anyChildMatches = true;
                    break;
                }
            }

            node.IsMatch = selfMatches;
            node.IsVisible = selfMatches || anyChildMatches;

            if (anyChildMatches)
            {
                node.IsExpanded = true;
            }
        }

        return root.IsVisible;
    }

    private static bool NodeMatches(HtmlTreeNode node, string query)
    {
        if (node.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(node.Value) &&
            node.Value.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (HtmlAttributeItem attr in node.Attributes)
        {
            if (attr.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (attr.Value is not null && attr.Value.Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private static int FindClosingTagIgnoreCase(string html, int startIndex, string closeToken)
    {
        int idx = startIndex;
        while (idx < html.Length)
        {
            int found = html.IndexOf(closeToken, idx, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                return -1;
            }

            int after = found + closeToken.Length;
            if (after >= html.Length || char.IsWhiteSpace(html[after]) || html[after] == '>')
            {
                return found;
            }

            idx = after;
        }

        return -1;
    }

    private static string CollapseWhitespace(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length);
        bool inSpace = false;
        foreach (char c in text.Trim())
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

    private static void SkipWhitespace(string text, ref int pos)
    {
        while (pos < text.Length && char.IsWhiteSpace(text[pos]))
        {
            pos++;
        }
    }

    private static bool StartsWithOrdinal(string text, int index, string value) =>
        index + value.Length <= text.Length &&
        string.Compare(text, index, value, 0, value.Length, StringComparison.Ordinal) == 0;

    private static bool StartsWithOrdinalIgnoreCase(string text, int index, string value) =>
        index + value.Length <= text.Length &&
        string.Compare(text, index, value, 0, value.Length, StringComparison.OrdinalIgnoreCase) == 0;

    private static bool IsTagNameStart(char c) => char.IsLetter(c);

    private static bool IsTagNameChar(char c) =>
        char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == ':';
}

