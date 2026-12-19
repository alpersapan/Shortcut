using System.Text;

namespace Shortcut.Tools.HtmlViewer;

public static class HtmlBeautifier
{
    private enum TokenKind
    {
        Doctype,
        Comment,
        OpenTag,
        CloseTag,
        Text,
        RawContent
    }

    private sealed record Token(
        TokenKind Kind,
        string Raw,
        string TagName = "",
        bool IsVoid = false,
        bool IsSelfClosing = false);

    private static readonly HashSet<string> VoidElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "area", "base", "br", "col", "embed", "hr", "img",
        "input", "link", "meta", "param", "source", "track", "wbr"
    };

    private static readonly HashSet<string> InlineElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "abbr", "acronym", "b", "bdi", "bdo", "big", "br", "button",
        "cite", "code", "data", "del", "dfn", "em", "font", "i", "img",
        "input", "ins", "kbd", "label", "mark", "q", "s", "samp", "small",
        "span", "strike", "strong", "sub", "sup", "time", "tt", "u", "var", "wbr"
    };

    private static readonly HashSet<string> RawTextElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style"
    };

    private static readonly HashSet<string> PreformattedElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "pre", "textarea"
    };

    public static string Format(string? html, int indentSize = 2)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        List<Token> tokens = Tokenize(html);
        var sb = new StringBuilder(html.Length + 256);
        var openStack = new Stack<string>();
        int indent = 0;

        int i = 0;
        while (i < tokens.Count)
        {
            Token token = tokens[i];

            switch (token.Kind)
            {
                case TokenKind.Doctype:
                    AppendLine(sb, indent, indentSize, NormalizeTagWhitespace(token.Raw));
                    i++;
                    break;

                case TokenKind.Comment:
                    AppendLine(sb, indent, indentSize, token.Raw.Trim());
                    i++;
                    break;

                case TokenKind.Text:
                {
                    // Collect a consecutive run of inline text + inline elements so they stay on one readable line.
                    string inlineLine = ConsumeInlineRun(tokens, ref i);
                    if (!string.IsNullOrEmpty(inlineLine))
                    {
                        AppendLine(sb, indent, indentSize, inlineLine);
                    }

                    break;
                }

                case TokenKind.OpenTag:
                {
                    string normalizedOpen = NormalizeTagWhitespace(token.Raw);

                    // Void or self-closing tag
                    if (token.IsVoid || token.IsSelfClosing)
                    {
                        if (InlineElements.Contains(token.TagName) && IsFollowedByInlineContent(tokens, i))
                        {
                            string inlineLine = ConsumeInlineRun(tokens, ref i);
                            if (!string.IsNullOrEmpty(inlineLine))
                            {
                                AppendLine(sb, indent, indentSize, inlineLine);
                            }
                        }
                        else
                        {
                            AppendLine(sb, indent, indentSize, normalizedOpen);
                            i++;
                        }

                        break;
                    }

                    // Raw text elements: <style> and <script>
                    if (RawTextElements.Contains(token.TagName))
                    {
                        i = WriteRawTextElement(tokens, i, normalizedOpen, indent, indentSize, sb);
                        break;
                    }

                    // Preformatted elements: <pre> and <textarea>
                    if (PreformattedElements.Contains(token.TagName))
                    {
                        i = WritePreformattedElement(tokens, i, normalizedOpen, indent, indentSize, sb);
                        break;
                    }

                    // Inline opening tag at top-level or inside block: keep entire inline flow together
                    if (InlineElements.Contains(token.TagName) && TryFindMatchingInlineSpan(tokens, i, out _))
                    {
                        string inlineLine = ConsumeInlineRun(tokens, ref i);
                        if (!string.IsNullOrEmpty(inlineLine))
                        {
                            AppendLine(sb, indent, indentSize, inlineLine);
                        }

                        break;
                    }

                    // Block element containing ONLY inline content / text (e.g. <p>Hello <b>world</b>!</p>, <title>App</title>)
                    if (TryConsumeInlineOnlyBlockElement(tokens, i, out string singleLineElement, out int nextIndex))
                    {
                        AppendLine(sb, indent, indentSize, singleLineElement);
                        i = nextIndex;
                        break;
                    }

                    // Standard multi-line block element
                    AppendLine(sb, indent, indentSize, normalizedOpen);
                    openStack.Push(token.TagName);
                    indent++;
                    i++;
                    break;
                }

                case TokenKind.CloseTag:
                {
                    if (openStack.Any(t => string.Equals(t, token.TagName, StringComparison.OrdinalIgnoreCase)))
                    {
                        while (openStack.Count > 0)
                        {
                            string popped = openStack.Pop();
                            indent = Math.Max(0, indent - 1);
                            if (string.Equals(popped, token.TagName, StringComparison.OrdinalIgnoreCase))
                            {
                                break;
                            }
                        }
                    }

                    AppendLine(sb, indent, indentSize, $"</{token.TagName}>");
                    i++;
                    break;
                }

                case TokenKind.RawContent:
                    if (!string.IsNullOrWhiteSpace(token.Raw))
                    {
                        AppendLine(sb, indent, indentSize, token.Raw.Trim());
                    }

                    i++;
                    break;
            }
        }

        return sb.ToString().TrimEnd();
    }

    public static string Minify(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        List<Token> tokens = Tokenize(html);
        var sb = new StringBuilder(html.Length);

        for (int i = 0; i < tokens.Count; i++)
        {
            Token token = tokens[i];

            switch (token.Kind)
            {
                case TokenKind.Doctype:
                case TokenKind.OpenTag:
                    sb.Append(NormalizeTagWhitespace(token.Raw));
                    break;

                case TokenKind.CloseTag:
                    sb.Append("</").Append(token.TagName).Append('>');
                    break;

                case TokenKind.Comment:
                    sb.Append(token.Raw);
                    break;

                case TokenKind.RawContent:
                    sb.Append(token.Raw);
                    break;

                case TokenKind.Text:
                {
                    if (string.IsNullOrWhiteSpace(token.Raw))
                    {
                        // Keep a single space ONLY if between inline content so words don't glue together.
                        bool prevIsInline = i > 0 && IsInlineContext(tokens[i - 1]);
                        bool nextIsInline = i + 1 < tokens.Count && IsInlineContext(tokens[i + 1]);
                        if (prevIsInline && nextIsInline)
                        {
                            sb.Append(' ');
                        }
                    }
                    else
                    {
                        bool leadingWs = char.IsWhiteSpace(token.Raw[0]);
                        bool trailingWs = char.IsWhiteSpace(token.Raw[^1]);
                        bool prevIsInline = i > 0 && IsInlineContext(tokens[i - 1]);
                        bool nextIsInline = i + 1 < tokens.Count && IsInlineContext(tokens[i + 1]);

                        if (leadingWs && prevIsInline)
                        {
                            sb.Append(' ');
                        }

                        sb.Append(CollapseInnerSpaces(token.Raw));

                        if (trailingWs && nextIsInline)
                        {
                            sb.Append(' ');
                        }
                    }

                    break;
                }
            }
        }

        return sb.ToString().Trim();
    }

    private static int WriteRawTextElement(
        List<Token> tokens,
        int openIndex,
        string normalizedOpen,
        int indent,
        int indentSize,
        StringBuilder sb)
    {
        Token openToken = tokens[openIndex];
        int idx = openIndex + 1;
        string rawBody = string.Empty;

        if (idx < tokens.Count && tokens[idx].Kind == TokenKind.RawContent)
        {
            rawBody = tokens[idx].Raw;
            idx++;
        }

        string closeTag = $"</{openToken.TagName}>";
        if (idx < tokens.Count &&
            tokens[idx].Kind == TokenKind.CloseTag &&
            string.Equals(tokens[idx].TagName, openToken.TagName, StringComparison.OrdinalIgnoreCase))
        {
            idx++;
        }

        if (string.IsNullOrWhiteSpace(rawBody))
        {
            AppendLine(sb, indent, indentSize, $"{normalizedOpen}{closeTag}");
            return idx;
        }

        string formattedBody = string.Equals(openToken.TagName, "style", StringComparison.OrdinalIgnoreCase)
            ? FormatCss(rawBody, indent + 1, indentSize)
            : FormatJs(rawBody, indent + 1, indentSize);

        AppendLine(sb, indent, indentSize, normalizedOpen);
        sb.AppendLine(formattedBody);
        AppendLine(sb, indent, indentSize, closeTag);
        return idx;
    }

    private static int WritePreformattedElement(
        List<Token> tokens,
        int openIndex,
        string normalizedOpen,
        int indent,
        int indentSize,
        StringBuilder sb)
    {
        Token openToken = tokens[openIndex];
        int idx = openIndex + 1;
        string rawBody = string.Empty;

        if (idx < tokens.Count && tokens[idx].Kind == TokenKind.RawContent)
        {
            rawBody = tokens[idx].Raw;
            idx++;
        }

        string closeTag = $"</{openToken.TagName}>";
        if (idx < tokens.Count &&
            tokens[idx].Kind == TokenKind.CloseTag &&
            string.Equals(tokens[idx].TagName, openToken.TagName, StringComparison.OrdinalIgnoreCase))
        {
            idx++;
        }

        sb.Append(new string(' ', indent * indentSize))
          .Append(normalizedOpen)
          .Append(rawBody)
          .AppendLine(closeTag);

        return idx;
    }

    private static bool TryConsumeInlineOnlyBlockElement(
        List<Token> tokens,
        int openIndex,
        out string renderedLine,
        out int nextIndex)
    {
        renderedLine = string.Empty;
        nextIndex = openIndex;

        Token open = tokens[openIndex];
        int depth = 0;
        var inner = new StringBuilder();
        int idx = openIndex + 1;

        while (idx < tokens.Count)
        {
            Token t = tokens[idx];

            if (t.Kind == TokenKind.CloseTag &&
                depth == 0 &&
                string.Equals(t.TagName, open.TagName, StringComparison.OrdinalIgnoreCase))
            {
                string content = inner.ToString().Trim();
                string openStr = NormalizeTagWhitespace(open.Raw);
                string candidate = $"{openStr}{content}</{open.TagName}>";

                // Keep on a single line if reasonably sized and single-line.
                if (candidate.Length <= 140 && !candidate.Contains('\n'))
                {
                    renderedLine = candidate;
                    nextIndex = idx + 1;
                    return true;
                }

                return false;
            }

            switch (t.Kind)
            {
                case TokenKind.Text:
                    AppendNormalizedInlineText(inner, t.Raw);
                    break;

                case TokenKind.OpenTag:
                    if (!InlineElements.Contains(t.TagName))
                    {
                        return false;
                    }

                    inner.Append(NormalizeTagWhitespace(t.Raw));
                    if (!t.IsVoid && !t.IsSelfClosing)
                    {
                        depth++;
                    }

                    break;

                case TokenKind.CloseTag:
                    if (!InlineElements.Contains(t.TagName) || depth <= 0)
                    {
                        return false;
                    }

                    depth--;
                    inner.Append("</").Append(t.TagName).Append('>');
                    break;

                default:
                    return false;
            }

            idx++;
        }

        return false;
    }

    private static bool TryFindMatchingInlineSpan(List<Token> tokens, int openIndex, out int endIndex)
    {
        endIndex = openIndex;
        int depth = 0;
        for (int idx = openIndex; idx < tokens.Count; idx++)
        {
            Token t = tokens[idx];
            if (t.Kind == TokenKind.OpenTag)
            {
                if (!InlineElements.Contains(t.TagName))
                {
                    return false;
                }

                if (!t.IsVoid && !t.IsSelfClosing)
                {
                    depth++;
                }
            }
            else if (t.Kind == TokenKind.CloseTag)
            {
                if (!InlineElements.Contains(t.TagName))
                {
                    return false;
                }

                depth--;
                if (depth <= 0)
                {
                    endIndex = idx;
                    return true;
                }
            }
            else if (t.Kind != TokenKind.Text)
            {
                return false;
            }
        }

        return false;
    }

    private static bool IsFollowedByInlineContent(List<Token> tokens, int index)
    {
        if (index + 1 >= tokens.Count)
        {
            return false;
        }

        Token next = tokens[index + 1];
        return (next.Kind == TokenKind.Text && !string.IsNullOrWhiteSpace(next.Raw))
               || (next.Kind == TokenKind.OpenTag && InlineElements.Contains(next.TagName));
    }

    private static string ConsumeInlineRun(List<Token> tokens, ref int index)
    {
        var sb = new StringBuilder();
        int inlineDepth = 0;

        while (index < tokens.Count)
        {
            Token t = tokens[index];

            if (t.Kind == TokenKind.Text)
            {
                AppendNormalizedInlineText(sb, t.Raw);
                index++;
                continue;
            }

            if (t.Kind == TokenKind.OpenTag && InlineElements.Contains(t.TagName))
            {
                sb.Append(NormalizeTagWhitespace(t.Raw));
                if (!t.IsVoid && !t.IsSelfClosing)
                {
                    inlineDepth++;
                }

                index++;
                continue;
            }

            if (t.Kind == TokenKind.CloseTag && InlineElements.Contains(t.TagName) && inlineDepth > 0)
            {
                inlineDepth--;
                sb.Append("</").Append(t.TagName).Append('>');
                index++;
                continue;
            }

            break;
        }

        return sb.ToString().Trim();
    }

    private static void AppendNormalizedInlineText(StringBuilder sb, string rawText)
    {
        if (rawText.Length == 0)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(rawText))
        {
            if (sb.Length > 0 && sb[^1] != ' ')
            {
                sb.Append(' ');
            }

            return;
        }

        bool leadingWs = char.IsWhiteSpace(rawText[0]);
        bool trailingWs = char.IsWhiteSpace(rawText[^1]);

        if (leadingWs && sb.Length > 0 && sb[^1] != ' ')
        {
            sb.Append(' ');
        }

        sb.Append(CollapseInnerSpaces(rawText));

        if (trailingWs)
        {
            sb.Append(' ');
        }
    }

    private static bool IsInlineContext(Token token) =>
        token.Kind == TokenKind.Text
        || ((token.Kind == TokenKind.OpenTag || token.Kind == TokenKind.CloseTag)
            && InlineElements.Contains(token.TagName));

    private static string FormatCss(string css, int baseIndent, int indentSize)
    {
        var sb = new StringBuilder(css.Length + 64);
        int level = baseIndent;
        int parenDepth = 0;
        bool atLineStart = true;
        bool inString = false;
        char stringChar = '\0';
        int i = 0;
        int len = css.Length;

        void EnsureIndent()
        {
            if (atLineStart)
            {
                sb.Append(new string(' ', Math.Max(0, level) * indentSize));
                atLineStart = false;
            }
        }

        void NewLine()
        {
            TrimTrailingSpaces(sb);
            if (sb.Length > 0 && sb[^1] != '\n')
            {
                sb.AppendLine();
            }

            atLineStart = true;
        }

        while (i < len)
        {
            char c = css[i];

            if (inString)
            {
                EnsureIndent();
                sb.Append(c);
                if (c == '\\' && i + 1 < len)
                {
                    sb.Append(css[++i]);
                }
                else if (c == stringChar)
                {
                    inString = false;
                }

                i++;
                continue;
            }

            // CSS comment /* ... */
            if (c == '/' && i + 1 < len && css[i + 1] == '*')
            {
                int end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
                string comment = end >= 0 ? css.Substring(i, end - i + 2) : css[i..];
                i = end >= 0 ? end + 2 : len;
                EnsureIndent();
                sb.Append(comment.Trim());
                NewLine();
                continue;
            }

            if (c == '"' || c == '\'')
            {
                inString = true;
                stringChar = c;
                EnsureIndent();
                sb.Append(c);
                i++;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (!atLineStart && sb.Length > 0 && sb[^1] != ' ' && sb[^1] != '(' && sb[^1] != ':')
                {
                    sb.Append(' ');
                }

                i++;
                continue;
            }

            if (c == '{')
            {
                TrimTrailingSpaces(sb);
                EnsureIndent();
                if (sb.Length > 0 && sb[^1] != ' ' && sb[^1] != '\n')
                {
                    sb.Append(' ');
                }

                sb.Append('{');
                level++;
                NewLine();
                i++;
                continue;
            }

            if (c == '}')
            {
                if (!atLineStart)
                {
                    NewLine();
                }

                level = Math.Max(baseIndent, level - 1);
                EnsureIndent();
                sb.Append('}');
                NewLine();
                i++;
                continue;
            }

            if (c == '(')
            {
                parenDepth++;
                EnsureIndent();
                sb.Append('(');
                i++;
                continue;
            }

            if (c == ')')
            {
                parenDepth = Math.Max(0, parenDepth - 1);
                EnsureIndent();
                sb.Append(')');
                i++;
                continue;
            }

            if (c == ';' && parenDepth == 0)
            {
                TrimTrailingSpaces(sb);
                EnsureIndent();
                sb.Append(';');
                NewLine();
                i++;
                continue;
            }

            if (c == ':' && parenDepth == 0 && level > baseIndent && !LooksLikePseudoSelector(css, i))
            {
                TrimTrailingSpaces(sb);
                EnsureIndent();
                sb.Append(": ");
                i++;
                while (i < len && char.IsWhiteSpace(css[i]))
                {
                    i++;
                }

                continue;
            }

            if (c == ',' && parenDepth == 0)
            {
                TrimTrailingSpaces(sb);
                EnsureIndent();
                sb.Append(", ");
                i++;
                while (i < len && char.IsWhiteSpace(css[i]))
                {
                    i++;
                }

                continue;
            }

            EnsureIndent();
            sb.Append(c);
            i++;
        }

        return sb.ToString().TrimEnd();
    }

    private static bool LooksLikePseudoSelector(string css, int colonIndex)
    {
        // If there is a '{' before the next ';' or '}', this colon belongs to a selector (e.g. a:hover { ... }).
        for (int k = colonIndex + 1; k < css.Length; k++)
        {
            char ch = css[k];
            if (ch == '{') return true;
            if (ch == ';' || ch == '}') return false;
        }

        return false;
    }

    private static bool CanStartJsRegex(StringBuilder sb)
    {
        int idx = sb.Length - 1;
        while (idx >= 0 && char.IsWhiteSpace(sb[idx]))
        {
            idx--;
        }

        if (idx < 0)
        {
            return true;
        }

        char prev = sb[idx];
        if ("=(,:[!&|?{};+-*%^~<>".Contains(prev))
        {
            return true;
        }

        if (char.IsLetter(prev))
        {
            int wordEnd = idx;
            while (idx >= 0 && (char.IsLetterOrDigit(sb[idx]) || sb[idx] == '_' || sb[idx] == '$'))
            {
                idx--;
            }

            string word = sb.ToString(idx + 1, wordEnd - idx);
            return word is "return" or "throw" or "case" or "in" or "of" or "typeof" or "void" or "delete" or "new" or "else" or "do";
        }

        return false;
    }

    private static string FormatJs(string js, int baseIndent, int indentSize)
    {
        var sb = new StringBuilder(js.Length + 64);
        int level = baseIndent;
        int parenDepth = 0;
        bool atLineStart = true;
        bool inString = false;
        char stringChar = '\0';
        int i = 0;
        int len = js.Length;

        void EnsureIndent()
        {
            if (atLineStart)
            {
                sb.Append(new string(' ', Math.Max(0, level) * indentSize));
                atLineStart = false;
            }
        }

        void NewLine()
        {
            TrimTrailingSpaces(sb);
            if (sb.Length > 0 && sb[^1] != '\n')
            {
                sb.AppendLine();
            }

            atLineStart = true;
        }

        while (i < len)
        {
            char c = js[i];

            if (inString)
            {
                EnsureIndent();
                sb.Append(c);
                if (c == '\\' && i + 1 < len)
                {
                    sb.Append(js[++i]);
                }
                else if (c == stringChar)
                {
                    inString = false;
                }

                i++;
                continue;
            }

            // Line comment // ...
            if (c == '/' && i + 1 < len && js[i + 1] == '/')
            {
                int end = js.IndexOf('\n', i + 2);
                string comment = end >= 0 ? js.Substring(i, end - i).TrimEnd('\r') : js[i..];
                i = end >= 0 ? end + 1 : len;
                EnsureIndent();
                sb.Append(comment);
                NewLine();
                continue;
            }

            // Block comment /* ... */
            if (c == '/' && i + 1 < len && js[i + 1] == '*')
            {
                int end = js.IndexOf("*/", i + 2, StringComparison.Ordinal);
                string comment = end >= 0 ? js.Substring(i, end - i + 2) : js[i..];
                i = end >= 0 ? end + 2 : len;
                EnsureIndent();
                sb.Append(comment.Trim());
                NewLine();
                continue;
            }

            // Regex literal /pattern/flags when '/' follows an operator/delimiter (prevents quotes inside /"/ or /'/ from toggling string mode)
            if (c == '/' && CanStartJsRegex(sb))
            {
                EnsureIndent();
                sb.Append('/');
                i++;
                bool inCharClass = false;
                while (i < len)
                {
                    char rc = js[i];
                    sb.Append(rc);
                    i++;

                    if (rc == '\\' && i < len)
                    {
                        sb.Append(js[i++]);
                        continue;
                    }

                    if (rc == '[')
                    {
                        inCharClass = true;
                        continue;
                    }

                    if (rc == ']')
                    {
                        inCharClass = false;
                        continue;
                    }

                    if (rc == '/' && !inCharClass)
                    {
                        // Consume trailing regex flags (g, i, m, s, u, y, d, v)
                        while (i < len && char.IsLetter(js[i]))
                        {
                            sb.Append(js[i++]);
                        }

                        break;
                    }

                    if (rc == '\n' || rc == '\r')
                    {
                        break;
                    }
                }

                continue;
            }

            if (c == '"' || c == '\'' || c == '`')
            {
                inString = true;
                stringChar = c;
                EnsureIndent();
                sb.Append(c);
                i++;
                continue;
            }

            if (c == '\r' || c == '\n')
            {
                if (!atLineStart)
                {
                    NewLine();
                }

                i++;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (!atLineStart && sb.Length > 0 && sb[^1] != ' ' && sb[^1] != '(')
                {
                    sb.Append(' ');
                }

                i++;
                continue;
            }

            if (c == '(')
            {
                parenDepth++;
                EnsureIndent();
                sb.Append('(');
                i++;
                continue;
            }

            if (c == ')')
            {
                parenDepth = Math.Max(0, parenDepth - 1);
                EnsureIndent();
                sb.Append(')');
                i++;
                continue;
            }

            if (c == '{')
            {
                TrimTrailingSpaces(sb);
                EnsureIndent();
                if (sb.Length > 0 && sb[^1] != ' ' && sb[^1] != '(' && sb[^1] != '\n')
                {
                    sb.Append(' ');
                }

                sb.Append('{');
                level++;
                NewLine();
                i++;
                continue;
            }

            if (c == '}')
            {
                if (!atLineStart)
                {
                    NewLine();
                }

                level = Math.Max(baseIndent, level - 1);
                EnsureIndent();
                sb.Append('}');

                // Peek ahead: keep `});` or `} else` clean
                int peek = i + 1;
                while (peek < len && char.IsWhiteSpace(js[peek]))
                {
                    peek++;
                }

                if (peek < len && (js[peek] == ';' || js[peek] == ')' || js[peek] == ','))
                {
                    i++;
                }
                else
                {
                    NewLine();
                    i++;
                }

                continue;
            }

            if (c == ';' && parenDepth == 0)
            {
                TrimTrailingSpaces(sb);
                EnsureIndent();
                sb.Append(';');
                NewLine();
                i++;
                continue;
            }

            EnsureIndent();
            sb.Append(c);
            i++;
        }

        return sb.ToString().TrimEnd();
    }

    private static List<Token> Tokenize(string html)
    {
        var tokens = new List<Token>();
        int i = 0;
        int len = html.Length;

        while (i < len)
        {
            if (html[i] == '<')
            {
                // Comment
                if (StartsWithOrdinal(html, i, "<!--"))
                {
                    int end = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    int next = end >= 0 ? end + 3 : len;
                    tokens.Add(new Token(TokenKind.Comment, html.Substring(i, next - i)));
                    i = next;
                    continue;
                }

                // Doctype
                if (StartsWithOrdinalIgnoreCase(html, i, "<!DOCTYPE"))
                {
                    int end = html.IndexOf('>', i + 9);
                    int next = end >= 0 ? end + 1 : len;
                    tokens.Add(new Token(TokenKind.Doctype, html.Substring(i, next - i)));
                    i = next;
                    continue;
                }

                // Close tag
                if (i + 1 < len && html[i + 1] == '/')
                {
                    int end = html.IndexOf('>', i + 2);
                    int next = end >= 0 ? end + 1 : len;
                    string tagName = end >= 0
                        ? html.Substring(i + 2, end - (i + 2)).Trim()
                        : html[(i + 2)..].Trim();
                    tokens.Add(new Token(TokenKind.CloseTag, html.Substring(i, next - i), tagName));
                    i = next;
                    continue;
                }

                // Open tag
                if (i + 1 < len && char.IsLetter(html[i + 1]))
                {
                    int nameStart = i + 1;
                    int pos = nameStart;
                    while (pos < len && (char.IsLetterOrDigit(html[pos]) || html[pos] == '-' || html[pos] == '_' || html[pos] == ':'))
                    {
                        pos++;
                    }

                    string tagName = html.Substring(nameStart, pos - nameStart);
                    int tagEnd = FindTagEnd(html, pos);
                    int next = tagEnd >= 0 ? tagEnd + 1 : len;
                    string rawTag = html.Substring(i, next - i);
                    bool selfClosing = rawTag.EndsWith("/>", StringComparison.Ordinal);
                    bool isVoid = VoidElements.Contains(tagName);

                    tokens.Add(new Token(TokenKind.OpenTag, rawTag, tagName, isVoid, selfClosing));
                    i = next;

                    // Capture raw inner content for <script>, <style>, <pre>, <textarea>
                    if (!isVoid && !selfClosing &&
                        (RawTextElements.Contains(tagName) || PreformattedElements.Contains(tagName)))
                    {
                        string closeToken = $"</{tagName}";
                        int closeIdx = FindClosingTagIgnoreCase(html, i, closeToken);
                        if (closeIdx >= 0)
                        {
                            string inner = html.Substring(i, closeIdx - i);
                            if (inner.Length > 0)
                            {
                                tokens.Add(new Token(TokenKind.RawContent, inner, tagName));
                            }

                            i = closeIdx;
                        }
                        else if (i < len)
                        {
                            tokens.Add(new Token(TokenKind.RawContent, html[i..], tagName));
                            i = len;
                        }
                    }

                    continue;
                }
            }

            // Text until next '<'
            int nextLt = html.IndexOf('<', i);
            if (nextLt == i)
            {
                nextLt = html.IndexOf('<', i + 1);
            }

            int endText = nextLt >= 0 ? nextLt : len;
            tokens.Add(new Token(TokenKind.Text, html.Substring(i, endText - i)));
            i = endText;
        }

        return tokens;
    }

    private static int FindTagEnd(string html, int start)
    {
        bool inQuote = false;
        char quoteChar = '\0';

        for (int i = start; i < html.Length; i++)
        {
            char c = html[i];
            if (inQuote)
            {
                if (c == quoteChar)
                {
                    inQuote = false;
                }
            }
            else if (c == '"' || c == '\'')
            {
                inQuote = true;
                quoteChar = c;
            }
            else if (c == '>')
            {
                return i;
            }
        }

        return -1;
    }

    private static string NormalizeTagWhitespace(string rawTag)
    {
        var sb = new StringBuilder(rawTag.Length);
        bool inQuote = false;
        char quoteChar = '\0';
        bool pendingSpace = false;

        foreach (char c in rawTag.Trim())
        {
            if (inQuote)
            {
                sb.Append(c);
                if (c == quoteChar)
                {
                    inQuote = false;
                }

                continue;
            }

            if (c == '"' || c == '\'')
            {
                if (pendingSpace && sb.Length > 0 && sb[^1] != '=' && sb[^1] != '<')
                {
                    sb.Append(' ');
                }

                pendingSpace = false;
                inQuote = true;
                quoteChar = c;
                sb.Append(c);
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                pendingSpace = true;
                continue;
            }

            if (c == '>' && sb.Length > 0)
            {
                pendingSpace = false;
                sb.Append('>');
                continue;
            }

            if (pendingSpace && sb.Length > 0 && sb[^1] != '<' && sb[^1] != '=' && c != '=')
            {
                sb.Append(' ');
            }

            pendingSpace = false;
            sb.Append(c);
        }

        return sb.ToString();
    }

    private static string CollapseInnerSpaces(string text)
    {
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

    private static void AppendLine(StringBuilder sb, int indent, int indentSize, string text)
    {
        sb.Append(new string(' ', Math.Max(0, indent) * indentSize)).AppendLine(text);
    }

    private static void TrimTrailingSpaces(StringBuilder sb)
    {
        while (sb.Length > 0 && (sb[^1] == ' ' || sb[^1] == '\t'))
        {
            sb.Length--;
        }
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

    private static bool StartsWithOrdinal(string text, int index, string value) =>
        index + value.Length <= text.Length &&
        string.Compare(text, index, value, 0, value.Length, StringComparison.Ordinal) == 0;

    private static bool StartsWithOrdinalIgnoreCase(string text, int index, string value) =>
        index + value.Length <= text.Length &&
        string.Compare(text, index, value, 0, value.Length, StringComparison.OrdinalIgnoreCase) == 0;
}

