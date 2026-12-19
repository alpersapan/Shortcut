using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Shortcut.Tools.XmlViewer;

public sealed record XmlParseResult(
    bool IsValid,
    bool IsEmpty,
    XmlTreeNode? RootNode,
    int ElementCount,
    int AttributeCount,
    string? ErrorMessage = null,
    int? ErrorLine = null,
    int? ErrorPosition = null);

public static class XmlViewerService
{
    private const int MaxTreeDepth = 200;

    public static XmlParseResult Parse(string? rawXml)
    {
        if (string.IsNullOrWhiteSpace(rawXml))
        {
            return new XmlParseResult(
                IsValid: true,
                IsEmpty: true,
                RootNode: null,
                ElementCount: 0,
                AttributeCount: 0);
        }

        try
        {
            XDocument doc = LoadSafeDocument(rawXml);
            if (doc.Root is null)
            {
                return new XmlParseResult(false, false, null, 0, 0, "XML kök elementi bulunamadı.");
            }

            int elementCount = 0;
            int attributeCount = 0;

            XmlTreeNode rootNode = BuildElementNode(
                doc.Root,
                parentXPath: string.Empty,
                siblingIndex: null,
                depth: 0,
                ref elementCount,
                ref attributeCount);

            return new XmlParseResult(
                IsValid: true,
                IsEmpty: false,
                RootNode: rootNode,
                ElementCount: elementCount,
                AttributeCount: attributeCount);
        }
        catch (XmlException ex)
        {
            return new XmlParseResult(
                IsValid: false,
                IsEmpty: false,
                RootNode: null,
                ElementCount: 0,
                AttributeCount: 0,
                ErrorMessage: ex.Message,
                ErrorLine: ex.LineNumber > 0 ? ex.LineNumber : null,
                ErrorPosition: ex.LinePosition > 0 ? ex.LinePosition : null);
        }
        catch (Exception ex)
        {
            return new XmlParseResult(
                IsValid: false,
                IsEmpty: false,
                RootNode: null,
                ElementCount: 0,
                AttributeCount: 0,
                ErrorMessage: ex.Message);
        }
    }

    public static string FormatPretty(string rawXml)
    {
        XDocument doc = LoadSafeDocument(rawXml);

        var writerSettings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "  ",
            NewLineChars = Environment.NewLine,
            OmitXmlDeclaration = doc.Declaration is null
        };

        return WriteDocument(doc, writerSettings);
    }

    public static string Minify(string rawXml)
    {
        XDocument doc = LoadSafeDocument(rawXml);

        var writerSettings = new XmlWriterSettings
        {
            Indent = false,
            NewLineHandling = NewLineHandling.None,
            OmitXmlDeclaration = doc.Declaration is null
        };

        return WriteDocument(doc, writerSettings);
    }

    public static int ApplySearch(XmlTreeNode? root, string? query)
    {
        if (root is null)
        {
            return 0;
        }

        string trimmed = query?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            ResetSearch(root);
            return 0;
        }

        int matchCount = 0;
        FilterNode(root, trimmed, ref matchCount);
        return matchCount;
    }

    public static void SetExpandedRecursive(XmlTreeNode? node, bool isExpanded)
    {
        if (node is null)
        {
            return;
        }

        var stack = new Stack<XmlTreeNode>();
        stack.Push(node);
        while (stack.Count > 0)
        {
            XmlTreeNode current = stack.Pop();
            current.IsExpanded = isExpanded;
            foreach (XmlTreeNode child in current.Children)
            {
                stack.Push(child);
            }
        }
    }

    private static XDocument LoadSafeDocument(string rawXml)
    {
        var readerSettings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = true,
            MaxCharactersFromEntities = 1024
        };

        using var stringReader = new StringReader(rawXml);
        using var xmlReader = XmlReader.Create(stringReader, readerSettings);
        return XDocument.Load(xmlReader, LoadOptions.SetLineInfo);
    }

    private static string WriteDocument(XDocument doc, XmlWriterSettings settings)
    {
        Encoding targetEncoding = ResolveDeclaredEncoding(doc.Declaration?.Encoding);
        settings.Encoding = targetEncoding;

        using var writer = new EncodedStringWriter(targetEncoding);
        using (var xmlWriter = XmlWriter.Create(writer, settings))
        {
            doc.Save(xmlWriter);
        }

        return writer.ToString();
    }

    private static Encoding ResolveDeclaredEncoding(string? encodingName)
    {
        if (!string.IsNullOrWhiteSpace(encodingName))
        {
            try
            {
                return Encoding.GetEncoding(encodingName.Trim());
            }
            catch
            {
                // Fall back to UTF-8 below.
            }
        }

        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    }

    private sealed class EncodedStringWriter(Encoding encoding) : StringWriter
    {
        public override Encoding Encoding => encoding;
    }

    private static XmlTreeNode BuildElementNode(
        XElement element,
        string parentXPath,
        int? siblingIndex,
        int depth,
        ref int elementCount,
        ref int attributeCount)
    {
        if (depth > MaxTreeDepth)
        {
            throw new InvalidOperationException($"XML iç içe derinlik sınırı ({MaxTreeDepth}) aşıldı.");
        }

        elementCount++;

        string displayName = GetQualifiedName(element);
        string xpathSegment = siblingIndex.HasValue ? $"{displayName}[{siblingIndex.Value}]" : displayName;
        string currentXPath = $"{parentXPath}/{xpathSegment}";

        var attributes = new List<XmlAttributeItem>();
        foreach (XAttribute attr in element.Attributes())
        {
            attributeCount++;
            attributes.Add(new XmlAttributeItem(GetAttributeName(attr), attr.Value));
        }

        // Pre-count sibling element occurrences so XPath includes [1], [2], ... when needed.
        var childElements = element.Elements().ToList();
        var nameTotals = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (XElement childEl in childElements)
        {
            string qName = GetQualifiedName(childEl);
            nameTotals[qName] = nameTotals.TryGetValue(qName, out int count) ? count + 1 : 1;
        }

        var nameSeen = new Dictionary<string, int>(StringComparer.Ordinal);
        var children = new ObservableCollection<XmlTreeNode>();
        bool hasMixedNonTextChildren = childElements.Count > 0 || element.Nodes().OfType<XCData>().Any();

        foreach (XNode node in element.Nodes())
        {
            switch (node)
            {
                case XElement childElement:
                {
                    string qName = GetQualifiedName(childElement);
                    nameSeen[qName] = nameSeen.TryGetValue(qName, out int seen) ? seen + 1 : 1;
                    int? index = nameTotals[qName] > 1 ? nameSeen[qName] : null;
                    children.Add(BuildElementNode(childElement, currentXPath, index, depth + 1, ref elementCount, ref attributeCount));
                    break;
                }

                case XComment comment:
                    children.Add(new XmlTreeNode
                    {
                        Kind = XmlTreeNodeKind.Comment,
                        Name = "<!-- -->",
                        Value = comment.Value.Trim(),
                        XPath = $"{currentXPath}/comment()",
                        RawXml = comment.ToString(),
                        IsExpanded = false
                    });
                    break;

                case XCData cdata:
                    children.Add(new XmlTreeNode
                    {
                        Kind = XmlTreeNodeKind.CData,
                        Name = "CDATA",
                        Value = cdata.Value,
                        XPath = $"{currentXPath}/text()",
                        RawXml = cdata.ToString(),
                        IsExpanded = false
                    });
                    break;

                case XText textNode when hasMixedNonTextChildren && !string.IsNullOrWhiteSpace(textNode.Value):
                    children.Add(new XmlTreeNode
                    {
                        Kind = XmlTreeNodeKind.CData,
                        Name = "#text",
                        Value = textNode.Value.Trim(),
                        XPath = $"{currentXPath}/text()",
                        RawXml = textNode.Value,
                        IsExpanded = false
                    });
                    break;
            }
        }

        string? leafValue = null;
        if (!hasMixedNonTextChildren)
        {
            string text = element.Value;
            if (!string.IsNullOrEmpty(text))
            {
                leafValue = text;
            }
        }

        XElement capturedElement = element;
        return new XmlTreeNode
        {
            Kind = XmlTreeNodeKind.Element,
            Name = displayName,
            Value = leafValue,
            XPath = currentXPath,
            RawXmlFactory = () => capturedElement.ToString(SaveOptions.None),
            Attributes = attributes,
            Children = children,
            IsExpanded = depth < 3
        };
    }

    private static string GetQualifiedName(XElement element)
    {
        if (element.Name.Namespace == XNamespace.None)
        {
            return element.Name.LocalName;
        }

        string? prefix = element.GetPrefixOfNamespace(element.Name.Namespace);
        return string.IsNullOrEmpty(prefix)
            ? element.Name.LocalName
            : $"{prefix}:{element.Name.LocalName}";
    }

    private static string GetAttributeName(XAttribute attr)
    {
        if (attr.IsNamespaceDeclaration)
        {
            return attr.Name.Namespace == XNamespace.None
                ? "xmlns"
                : $"xmlns:{attr.Name.LocalName}";
        }

        if (attr.Name.Namespace == XNamespace.None)
        {
            return attr.Name.LocalName;
        }

        string? prefix = attr.Parent?.GetPrefixOfNamespace(attr.Name.Namespace);
        return string.IsNullOrEmpty(prefix)
            ? attr.Name.LocalName
            : $"{prefix}:{attr.Name.LocalName}";
    }

    private static void ResetSearch(XmlTreeNode node)
    {
        node.IsMatch = false;
        node.IsVisible = true;
        foreach (XmlTreeNode child in node.Children)
        {
            ResetSearch(child);
        }
    }

    private static bool FilterNode(XmlTreeNode node, string query, ref int matchCount)
    {
        bool selfMatches = NodeMatches(node, query);
        if (selfMatches)
        {
            matchCount++;
        }

        bool anyChildMatches = false;
        foreach (XmlTreeNode child in node.Children)
        {
            if (FilterNode(child, query, ref matchCount))
            {
                anyChildMatches = true;
            }
        }

        node.IsMatch = selfMatches;
        node.IsVisible = selfMatches || anyChildMatches;

        if (anyChildMatches)
        {
            node.IsExpanded = true;
        }

        return node.IsVisible;
    }

    private static bool NodeMatches(XmlTreeNode node, string query)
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

        foreach (XmlAttributeItem attr in node.Attributes)
        {
            if (attr.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                attr.Value.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

