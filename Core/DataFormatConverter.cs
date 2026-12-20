using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;

namespace Shortcut.Core;

public static class DataFormatConverter
{
    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static bool LooksLikeValidJson(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2_000_000)
        {
            return false;
        }

        string trimmed = text.Trim();
        if (!((trimmed.StartsWith('{') && trimmed.EndsWith('}')) ||
              (trimmed.StartsWith('[') && trimmed.EndsWith(']'))))
        {
            return false;
        }

        try
        {
            using JsonDocument _ = JsonDocument.Parse(trimmed);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool LooksLikeValidXml(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2_000_000)
        {
            return false;
        }

        string trimmed = text.Trim();
        if (!trimmed.StartsWith('<') || !trimmed.EndsWith('>'))
        {
            return false;
        }

        // Avoid claiming obvious HTML5 documents as XML when checking clipboard.
        if (trimmed.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };
            using var sr = new StringReader(trimmed);
            using var xr = XmlReader.Create(sr, settings);
            XDocument doc = XDocument.Load(xr);
            return doc.Root is not null;
        }
        catch
        {
            return false;
        }
    }

    public static bool LooksLikeHtml(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2_000_000)
        {
            return false;
        }

        string trimmed = text.Trim();
        if (!trimmed.Contains('<') || !trimmed.Contains('>'))
        {
            return false;
        }

        string lower = trimmed.Length > 400 ? trimmed[..400].ToLowerInvariant() : trimmed.ToLowerInvariant();
        return lower.Contains("<!doctype html") ||
               lower.Contains("<html") ||
               lower.Contains("<body") ||
               lower.Contains("<div") ||
               lower.Contains("<section") ||
               lower.Contains("<table") ||
               lower.Contains("<form") ||
               lower.Contains("<p>") ||
               lower.Contains("<p ") ||
               lower.Contains("<span") ||
               lower.Contains("<style") ||
               lower.Contains("<script");
    }

    public static string JsonToXml(string rawJson)
    {
        using JsonDocument doc = JsonDocument.Parse(rawJson);
        XElement root = doc.RootElement.ValueKind == JsonValueKind.Object &&
                        doc.RootElement.EnumerateObject().Count() == 1
            ? BuildSingleRootObject(doc.RootElement)
            : BuildXmlElement("Root", doc.RootElement);

        var xdoc = new XDocument(new XDeclaration("1.0", "utf-8", null), root);
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var settings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "  ",
            Encoding = utf8,
            OmitXmlDeclaration = false
        };

        using var writer = new Utf8StringWriter(utf8);
        using (var xmlWriter = XmlWriter.Create(writer, settings))
        {
            xdoc.Save(xmlWriter);
        }

        return writer.ToString();
    }

    private static XElement BuildSingleRootObject(JsonElement obj)
    {
        JsonProperty single = obj.EnumerateObject().First();
        return BuildXmlElement(single.Name, single.Value);
    }

    private static XElement BuildXmlElement(string name, JsonElement element)
    {
        string safeName = SanitizeXmlName(name);
        var el = new XElement(safeName);

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty prop in element.EnumerateObject())
                {
                    if (prop.Name.StartsWith('@') && prop.Name.Length > 1 && IsScalar(prop.Value))
                    {
                        el.SetAttributeValue(SanitizeXmlName(prop.Name[1..]), ScalarToString(prop.Value));
                    }
                    else if (prop.Value.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement item in prop.Value.EnumerateArray())
                        {
                            el.Add(BuildXmlElement(prop.Name, item));
                        }
                    }
                    else
                    {
                        el.Add(BuildXmlElement(prop.Name, prop.Value));
                    }
                }
                break;

            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                {
                    el.Add(BuildXmlElement("Item", item));
                }
                break;

            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                break;

            default:
                el.Value = ScalarToString(element);
                break;
        }

        return el;
    }

    public static string XmlToJson(string rawXml)
    {
        var readerSettings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = true
        };

        using var sr = new StringReader(rawXml);
        using var xr = XmlReader.Create(sr, readerSettings);
        XDocument doc = XDocument.Load(xr);

        if (doc.Root is null)
        {
            throw new InvalidOperationException("XML kök elementi bulunamadı.");
        }

        var rootDict = new Dictionary<string, object?>
        {
            [doc.Root.Name.LocalName] = ConvertXmlElementToObject(doc.Root)
        };

        return JsonSerializer.Serialize(rootDict, PrettyJsonOptions);
    }

    private static object? ConvertXmlElementToObject(XElement element)
    {
        bool hasAttrs = element.HasAttributes;
        bool hasChildren = element.HasElements;

        if (!hasAttrs && !hasChildren)
        {
            return ParseScalarXmlValue(element.Value);
        }

        var dict = new Dictionary<string, object?>();

        foreach (XAttribute attr in element.Attributes())
        {
            if (attr.IsNamespaceDeclaration)
            {
                continue;
            }

            dict[$"@{attr.Name.LocalName}"] = ParseScalarXmlValue(attr.Value);
        }

        foreach (IGrouping<string, XElement> group in element.Elements().GroupBy(e => e.Name.LocalName))
        {
            List<XElement> items = group.ToList();
            dict[group.Key] = items.Count == 1
                ? ConvertXmlElementToObject(items[0])
                : items.Select(ConvertXmlElementToObject).ToList();
        }

        string directText = string.Concat(element.Nodes().OfType<XText>().Select(t => t.Value)).Trim();
        if (!string.IsNullOrEmpty(directText))
        {
            dict["#text"] = ParseScalarXmlValue(directText);
        }

        return dict;
    }

    public static string JsonToCSharpModels(string rawJson, string rootName = "RootModel")
    {
        using JsonDocument doc = JsonDocument.Parse(rawJson);
        JsonElement root = doc.RootElement;

        if (root.ValueKind == JsonValueKind.Array)
        {
            root = root.EnumerateArray().FirstOrDefault(e => e.ValueKind == JsonValueKind.Object);
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException("C# sınıfı üretmek için JSON nesnesi ({ ... }) veya nesne dizisi ([ { ... } ]) gerekir.");
            }
        }
        else if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("C# sınıfı üretmek için JSON nesnesi ({ ... }) gerekir.");
        }

        var generated = new List<(string Name, string Code)>();
        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        GenerateCSharpClassFromJson(rootName, root, generated, usedNames);

        var sb = new StringBuilder();
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("using System.Text.Json.Serialization;");
        sb.AppendLine();

        for (int i = 0; i < generated.Count; i++)
        {
            sb.Append(generated[i].Code);
            if (i < generated.Count - 1)
            {
                sb.AppendLine();
            }
        }

        return sb.ToString().TrimEnd();
    }

    public static string XmlToCSharpClasses(string rawXml)
    {
        var readerSettings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = true
        };

        using var sr = new StringReader(rawXml);
        using var xr = XmlReader.Create(sr, readerSettings);
        XDocument doc = XDocument.Load(xr);

        if (doc.Root is null)
        {
            throw new InvalidOperationException("XML kök elementi bulunamadı.");
        }

        var generated = new List<(string Name, string Code)>();
        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        GenerateCSharpClassFromXml(doc.Root, isRoot: true, generated, usedNames);

        var sb = new StringBuilder();
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("using System.Xml.Serialization;");
        sb.AppendLine();

        for (int i = 0; i < generated.Count; i++)
        {
            sb.Append(generated[i].Code);
            if (i < generated.Count - 1)
            {
                sb.AppendLine();
            }
        }

        return sb.ToString().TrimEnd();
    }

    public static string SortXml(string rawXml)
    {
        var readerSettings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = true
        };

        using var sr = new StringReader(rawXml);
        using var xr = XmlReader.Create(sr, readerSettings);
        XDocument doc = XDocument.Load(xr);

        if (doc.Root is null)
        {
            throw new InvalidOperationException("XML kök elementi bulunamadı.");
        }

        SortXmlElementRecursive(doc.Root);

        Encoding targetEncoding = ResolveXmlEncoding(doc.Declaration?.Encoding);
        var writerSettings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "  ",
            NewLineChars = Environment.NewLine,
            Encoding = targetEncoding,
            OmitXmlDeclaration = doc.Declaration is null
        };

        using var writer = new Utf8StringWriter(targetEncoding);
        using (var xmlWriter = XmlWriter.Create(writer, writerSettings))
        {
            doc.Save(xmlWriter);
        }

        return writer.ToString();
    }

    public static string UnescapeXml(string rawText)
    {
        string candidate = rawText.Trim();
        if (candidate.Length == 0)
        {
            throw new InvalidOperationException("Çözülecek metin boş.");
        }

        // Case 1: JSON / C# string literal containing escaped XML (possibly double-escaped).
        for (int depth = 0; depth < 3; depth++)
        {
            if (candidate.StartsWith('"') && candidate.EndsWith('"'))
            {
                try
                {
                    string? unescaped = JsonSerializer.Deserialize<string>(candidate);
                    if (unescaped is not null)
                    {
                        candidate = unescaped.Trim();
                        continue;
                    }
                }
                catch
                {
                    break;
                }
            }

            break;
        }

        // Unquoted backslash-escaped XML, e.g. <Root id=\"1\">\n<Ad>Ali</Ad></Root>
        if (!LooksLikeValidXml(candidate) &&
            (candidate.Contains("\\\"", StringComparison.Ordinal) || candidate.Contains("\\n", StringComparison.Ordinal)))
        {
            candidate = candidate
                .Replace("\\\"", "\"", StringComparison.Ordinal)
                .Replace("\\r\\n", "\n", StringComparison.Ordinal)
                .Replace("\\n", "\n", StringComparison.Ordinal)
                .Replace("\\r", "\r", StringComparison.Ordinal)
                .Replace("\\t", "\t", StringComparison.Ordinal)
                .Replace("\\\\", "\\", StringComparison.Ordinal)
                .Trim();
        }

        // Case 2: XML/HTML entity-escaped XML (common in SOAP / nested XML payloads), e.g. &lt;Root&gt;...&lt;/Root&gt;
        for (int depth = 0; depth < 2; depth++)
        {
            if (!LooksLikeValidXml(candidate) && candidate.Contains("&lt;", StringComparison.OrdinalIgnoreCase))
            {
                candidate = WebUtility.HtmlDecode(candidate).Trim();
            }
            else
            {
                break;
            }
        }

        var readerSettings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = true
        };

        using var sr = new StringReader(candidate);
        using var xr = XmlReader.Create(sr, readerSettings);
        XDocument doc = XDocument.Load(xr);
        if (doc.Root is null)
        {
            throw new InvalidOperationException("Geçerli XML kök elementi bulunamadı.");
        }

        Encoding targetEncoding = ResolveXmlEncoding(doc.Declaration?.Encoding);
        var writerSettings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "  ",
            NewLineChars = Environment.NewLine,
            Encoding = targetEncoding,
            OmitXmlDeclaration = doc.Declaration is null
        };

        using var writer = new Utf8StringWriter(targetEncoding);
        using (var xmlWriter = XmlWriter.Create(writer, writerSettings))
        {
            doc.Save(xmlWriter);
        }

        return writer.ToString();
    }

    public static string XmlToCsv(string rawXml) =>
        JsonToCsv(XmlToJson(rawXml));

    private static void SortXmlElementRecursive(XElement element)
    {
        if (element.HasAttributes)
        {
            List<XAttribute> sortedAttrs = element.Attributes()
                .OrderBy(a => a.IsNamespaceDeclaration ? 0 : 1)
                .ThenBy(a => a.Name.LocalName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.Name.LocalName, StringComparer.Ordinal)
                .ToList();
            element.ReplaceAttributes(sortedAttrs);
        }

        List<XElement> childElements = element.Elements().ToList();
        foreach (XElement child in childElements)
        {
            SortXmlElementRecursive(child);
        }

        // Only reorder child elements when there is no mixed direct text content.
        bool hasDirectText = element.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value));
        if (childElements.Count > 1 && !hasDirectText)
        {
            List<XNode> nonElementNodes = element.Nodes().Where(n => n is not XElement).ToList();
            List<XElement> sortedChildren = childElements
                .OrderBy(e => e.Name.LocalName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.Name.LocalName, StringComparer.Ordinal)
                .ToList();

            element.RemoveNodes();
            foreach (XNode nonEl in nonElementNodes)
            {
                element.Add(nonEl);
            }

            foreach (XElement child in sortedChildren)
            {
                element.Add(child);
            }
        }
    }

    private static Encoding ResolveXmlEncoding(string? encodingName)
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

    public static string UnescapeJson(string rawText)
    {
        string trimmed = rawText.Trim();
        if (trimmed.Length == 0)
        {
            throw new InvalidOperationException("Çözülecek metin boş.");
        }

        // Case 1: Valid JSON string literal containing escaped JSON (possibly double-escaped).
        string candidate = trimmed;
        for (int depth = 0; depth < 3; depth++)
        {
            if (candidate.StartsWith('"') && candidate.EndsWith('"'))
            {
                try
                {
                    string? unescaped = JsonSerializer.Deserialize<string>(candidate);
                    if (unescaped is not null)
                    {
                        candidate = unescaped.Trim();
                        continue;
                    }
                }
                catch
                {
                    break;
                }
            }

            break;
        }

        // Case 2: Raw escaped fragment without outer quotes, e.g. {\"id\":1,\"ad\":\"Ali\"}
        if (!LooksLikeValidJson(candidate) && candidate.Contains("\\\"", StringComparison.Ordinal))
        {
            string wrapped = "\"" + candidate.Replace("\r", "\\r").Replace("\n", "\\n") + "\"";
            try
            {
                string? unescaped = JsonSerializer.Deserialize<string>(wrapped);
                if (!string.IsNullOrWhiteSpace(unescaped))
                {
                    candidate = unescaped.Trim();
                }
            }
            catch
            {
                // Fallback: basic unescape of common sequences
                candidate = candidate
                    .Replace("\\\"", "\"", StringComparison.Ordinal)
                    .Replace("\\n", "\n", StringComparison.Ordinal)
                    .Replace("\\r", "\r", StringComparison.Ordinal)
                    .Replace("\\t", "\t", StringComparison.Ordinal)
                    .Replace("\\\\", "\\", StringComparison.Ordinal);
            }
        }

        using JsonDocument doc = JsonDocument.Parse(candidate);
        return JsonSerializer.Serialize(doc.RootElement, PrettyJsonOptions);
    }

    public static string SortJsonKeys(string rawJson)
    {
        JsonNode? root = JsonNode.Parse(rawJson);
        if (root is null)
        {
            return "null";
        }

        JsonNode? sorted = SortJsonNodeRecursive(root);
        return sorted is null ? "null" : sorted.ToJsonString(PrettyJsonOptions);
    }

    public static string JsonToCsv(string rawJson)
    {
        using JsonDocument doc = JsonDocument.Parse(rawJson);
        JsonElement root = doc.RootElement;

        // 1. Prefer a root or nested array of objects (e.g. [ {...}, {...} ] or { "items": [ {...} ] }).
        JsonElement? objectArray = FindObjectArray(root);
        if (objectArray is not null)
        {
            var rows = new List<Dictionary<string, string>>();
            var columns = new List<string>();
            var columnSet = new HashSet<string>(StringComparer.Ordinal);

            foreach (JsonElement item in objectArray.Value.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var row = new Dictionary<string, string>(StringComparer.Ordinal);
                FlattenJsonElement(item, prefix: string.Empty, row, columns, columnSet);
                rows.Add(row);
            }

            if (columns.Count > 0 && rows.Count > 0)
            {
                return BuildCsvString(columns, rows);
            }
        }

        // 2. Single JSON object -> flatten nested properties with dot paths into a 1-row CSV.
        if (root.ValueKind == JsonValueKind.Object)
        {
            var columns = new List<string>();
            var columnSet = new HashSet<string>(StringComparer.Ordinal);
            var row = new Dictionary<string, string>(StringComparer.Ordinal);
            FlattenJsonElement(root, prefix: string.Empty, row, columns, columnSet);

            if (columns.Count == 0)
            {
                throw new InvalidOperationException("Boş JSON nesnesinden CSV üretilemez.");
            }

            return BuildCsvString(columns, [row]);
        }

        // 3. Array of primitive values -> single-column CSV.
        if (root.ValueKind == JsonValueKind.Array)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Value");
            int count = 0;
            foreach (JsonElement item in root.EnumerateArray())
            {
                sb.AppendLine(EscapeCsvCell(FormatScalarOrArray(item)));
                count++;
            }

            if (count == 0)
            {
                throw new InvalidOperationException("Boş JSON dizisinden CSV üretilemez.");
            }

            return sb.ToString().TrimEnd();
        }

        throw new InvalidOperationException("CSV üretmek için JSON nesnesi veya dizisi gerekir.");
    }

    private static void FlattenJsonElement(
        JsonElement element,
        string prefix,
        Dictionary<string, string> row,
        List<string> columns,
        HashSet<string> columnSet)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in element.EnumerateObject())
            {
                string key = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
                if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    if (prop.Value.EnumerateObject().Any())
                    {
                        FlattenJsonElement(prop.Value, key, row, columns, columnSet);
                    }
                    else
                    {
                        AddCsvColumnValue(key, string.Empty, row, columns, columnSet);
                    }
                }
                else
                {
                    AddCsvColumnValue(key, FormatScalarOrArray(prop.Value), row, columns, columnSet);
                }
            }
        }
        else if (!string.IsNullOrEmpty(prefix))
        {
            AddCsvColumnValue(prefix, FormatScalarOrArray(element), row, columns, columnSet);
        }
    }

    private static void AddCsvColumnValue(
        string key,
        string value,
        Dictionary<string, string> row,
        List<string> columns,
        HashSet<string> columnSet)
    {
        if (columnSet.Add(key))
        {
            columns.Add(key);
        }

        row[key] = value;
    }

    private static string FormatScalarOrArray(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
            JsonValueKind.String => element.GetString() ?? string.Empty,
            JsonValueKind.Array when element.EnumerateArray().All(IsScalar) =>
                string.Join("; ", element.EnumerateArray().Select(ScalarToString)),
            _ => element.GetRawText()
        };
    }

    private static string BuildCsvString(List<string> columns, List<Dictionary<string, string>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", columns.Select(EscapeCsvCell)));

        foreach (Dictionary<string, string> row in rows)
        {
            sb.AppendLine(string.Join(",", columns.Select(col =>
                EscapeCsvCell(row.TryGetValue(col, out string? val) ? val : string.Empty))));
        }

        return sb.ToString().TrimEnd();
    }

    private static JsonElement? FindObjectArray(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array &&
            root.EnumerateArray().Any(e => e.ValueKind == JsonValueKind.Object))
        {
            return root;
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        // Breadth-first search for a nested array of objects (e.g. { "data": { "items": [ {...} ] } }).
        var queue = new Queue<JsonElement>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            JsonElement current = queue.Dequeue();
            foreach (JsonProperty prop in current.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Array &&
                    prop.Value.EnumerateArray().Any(e => e.ValueKind == JsonValueKind.Object))
                {
                    return prop.Value;
                }

                if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    queue.Enqueue(prop.Value);
                }
            }
        }

        return null;
    }

    private static string EscapeCsvCell(string value)
    {
        bool needsQuotes = value.IndexOfAny([',', '"', '\r', '\n']) >= 0;
        if (!needsQuotes)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private static JsonNode? SortJsonNodeRecursive(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
            {
                var sortedObj = new JsonObject();
                foreach (KeyValuePair<string, JsonNode?> kvp in obj
                    .OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(k => k.Key, StringComparer.Ordinal))
                {
                    sortedObj[kvp.Key] = SortJsonNodeRecursive(kvp.Value);
                }

                return sortedObj;
            }

            case JsonArray arr:
            {
                var sortedArr = new JsonArray();
                foreach (JsonNode? item in arr)
                {
                    sortedArr.Add(SortJsonNodeRecursive(item));
                }

                return sortedArr;
            }

            default:
                return node?.DeepClone();
        }
    }

    private static string GenerateCSharpClassFromXml(
        XElement element,
        bool isRoot,
        List<(string Name, string Code)> generated,
        HashSet<string> usedNames)
    {
        string rawLocalName = element.Name.LocalName;
        string typeName = EnsureUniqueName(ToPascalCase(rawLocalName), usedNames);
        int insertSlot = generated.Count;
        generated.Add((typeName, string.Empty));

        var sb = new StringBuilder();
        if (isRoot)
        {
            string escapedRoot = rawLocalName.Replace("\\", "\\\\").Replace("\"", "\\\"");
            sb.AppendLine($"[XmlRoot(\"{escapedRoot}\")]");
        }

        sb.AppendLine($"public class {typeName}");
        sb.AppendLine("{");

        var usedPropNames = new HashSet<string>(StringComparer.Ordinal);

        // Attributes -> [XmlAttribute]
        foreach (XAttribute attr in element.Attributes())
        {
            if (attr.IsNamespaceDeclaration)
            {
                continue;
            }

            string attrLocalName = attr.Name.LocalName;
            string csPropName = EnsureUniqueName(ToPascalCase(attrLocalName), usedPropNames);
            string csType = InferXmlScalarCSharpType(attr.Value);
            string escapedAttr = attrLocalName.Replace("\\", "\\\\").Replace("\"", "\\\"");

            sb.AppendLine($"    [XmlAttribute(\"{escapedAttr}\")]");
            string defaultInit = csType == "string" ? " = string.Empty;" : string.Empty;
            sb.AppendLine($"    public {csType} {csPropName} {{ get; set; }}{defaultInit}");
        }

        // Child elements grouped by local name
        foreach (IGrouping<string, XElement> group in element.Elements().GroupBy(e => e.Name.LocalName))
        {
            List<XElement> items = group.ToList();
            string childXmlName = group.Key;
            bool isList = items.Count > 1;
            bool hasComplexChild = items.Any(e => e.HasElements || e.Attributes().Any(a => !a.IsNamespaceDeclaration));

            string escapedEl = childXmlName.Replace("\\", "\\\\").Replace("\"", "\\\"");
            string csPropName = EnsureUniqueName(
                ToPascalCase(isList ? PluralizeHint(childXmlName) : childXmlName),
                usedPropNames);

            if (hasComplexChild)
            {
                XElement representative = items.OrderByDescending(e => e.Elements().Count() + e.Attributes().Count()).First();
                string childClassName = GenerateCSharpClassFromXml(representative, isRoot: false, generated, usedNames);

                sb.AppendLine($"    [XmlElement(\"{escapedEl}\")]");
                if (isList)
                {
                    sb.AppendLine($"    public List<{childClassName}> {csPropName} {{ get; set; }} = new();");
                }
                else
                {
                    sb.AppendLine($"    public {childClassName}? {csPropName} {{ get; set; }}");
                }
            }
            else
            {
                string elemType = InferXmlScalarListType(items);
                sb.AppendLine($"    [XmlElement(\"{escapedEl}\")]");
                if (isList)
                {
                    sb.AppendLine($"    public List<{elemType}> {csPropName} {{ get; set; }} = new();");
                }
                else
                {
                    string defaultInit = elemType == "string" ? " = string.Empty;" : string.Empty;
                    sb.AppendLine($"    public {elemType} {csPropName} {{ get; set; }}{defaultInit}");
                }
            }
        }

        // Direct text content alongside attributes/children -> [XmlText]
        string directText = string.Concat(element.Nodes().OfType<XText>().Select(t => t.Value)).Trim();
        if (!string.IsNullOrEmpty(directText) && (element.HasAttributes || element.HasElements))
        {
            string csPropName = EnsureUniqueName("Value", usedPropNames);
            string csType = InferXmlScalarCSharpType(directText);
            string defaultInit = csType == "string" ? " = string.Empty;" : string.Empty;
            sb.AppendLine("    [XmlText]");
            sb.AppendLine($"    public {csType} {csPropName} {{ get; set; }}{defaultInit}");
        }

        sb.AppendLine("}");
        generated[insertSlot] = (typeName, sb.ToString());
        return typeName;
    }

    private static string InferXmlScalarListType(List<XElement> items)
    {
        HashSet<string> types = items.Select(e => InferXmlScalarCSharpType(e.Value.Trim())).ToHashSet(StringComparer.Ordinal);
        if (types.Count == 1)
        {
            return types.First();
        }

        if (types.All(t => t is "int" or "long" or "decimal"))
        {
            return types.Contains("decimal") ? "decimal" : "long";
        }

        return "string";
    }

    private static string InferXmlScalarCSharpType(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "string";
        }

        if (bool.TryParse(value, out _))
        {
            return "bool";
        }

        // Preserve leading-zero values (phone numbers, IDs, postal codes) as string
        if (value.Length > 1 && value[0] == '0' && value[1] != '.')
        {
            return "string";
        }

        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            return "int";
        }

        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            return "long";
        }

        if (decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
        {
            return "decimal";
        }

        if (value.Length >= 10 &&
            DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
        {
            return "DateTime";
        }

        return "string";
    }

    private static string PluralizeHint(string name)
    {
        if (name.EndsWith('s') || name.EndsWith('S'))
        {
            return name;
        }

        return name + "List";
    }

    private static string GenerateCSharpClassFromJson(
        string desiredName,
        JsonElement obj,
        List<(string Name, string Code)> generated,
        HashSet<string> usedNames)
    {
        string typeName = EnsureUniqueName(ToPascalCase(desiredName), usedNames);
        int insertSlot = generated.Count;
        generated.Add((typeName, string.Empty));

        var sb = new StringBuilder();
        sb.AppendLine($"public class {typeName}");
        sb.AppendLine("{");

        var usedPropNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonProperty prop in obj.EnumerateObject())
        {
            string csPropName = EnsureUniqueName(ToPascalCase(prop.Name), usedPropNames);
            string csType = InferCSharpType(prop.Name, prop.Value, generated, usedNames);

            if (!string.Equals(csPropName, prop.Name, StringComparison.Ordinal))
            {
                string escapedJsonName = prop.Name.Replace("\\", "\\\\").Replace("\"", "\\\"");
                sb.AppendLine($"    [JsonPropertyName(\"{escapedJsonName}\")]");
            }

            string defaultInit = csType.EndsWith('?') ? string.Empty
                : csType == "string" ? " = string.Empty;"
                : csType.StartsWith("List<", StringComparison.Ordinal) ? " = new();"
                : string.Empty;

            sb.AppendLine($"    public {csType} {csPropName} {{ get; set; }}{defaultInit}");
        }

        sb.AppendLine("}");
        generated[insertSlot] = (typeName, sb.ToString());
        return typeName;
    }

    private static string InferCSharpType(
        string propName,
        JsonElement value,
        List<(string Name, string Code)> generated,
        HashSet<string> usedNames)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                string? str = value.GetString();
                if (!string.IsNullOrEmpty(str) &&
                    str.Length >= 10 &&
                    DateTime.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
                {
                    return "DateTime";
                }

                return "string";

            case JsonValueKind.Number:
                if (value.TryGetInt32(out _)) return "int";
                if (value.TryGetInt64(out _)) return "long";
                return "decimal";

            case JsonValueKind.True:
            case JsonValueKind.False:
                return "bool";

            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return "object?";

            case JsonValueKind.Object:
                return GenerateCSharpClassFromJson(propName, value, generated, usedNames) + "?";

            case JsonValueKind.Array:
            {
                JsonElement? firstNonNull = null;
                foreach (JsonElement item in value.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Null && item.ValueKind != JsonValueKind.Undefined)
                    {
                        firstNonNull = item;
                        break;
                    }
                }

                if (firstNonNull is null)
                {
                    return "List<object?>";
                }

                string singularName = SingularizeHint(propName);
                string elemType = InferCSharpType(singularName, firstNonNull.Value, generated, usedNames).TrimEnd('?');
                return $"List<{elemType}>";
            }

            default:
                return "object?";
        }
    }

    private static string SingularizeHint(string name)
    {
        if (name.Length > 3 && name.EndsWith("ies", StringComparison.OrdinalIgnoreCase))
        {
            return name[..^3] + "y";
        }

        if (name.Length > 2 && name.EndsWith('s') && !name.EndsWith("ss", StringComparison.OrdinalIgnoreCase))
        {
            return name[..^1];
        }

        return name + "Item";
    }

    private static string ToPascalCase(string raw)
    {
        var sb = new StringBuilder();
        bool capitalizeNext = true;

        foreach (char c in raw)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(capitalizeNext ? char.ToUpperInvariant(c) : c);
                capitalizeNext = false;
            }
            else
            {
                capitalizeNext = true;
            }
        }

        if (sb.Length == 0)
        {
            return "Value";
        }

        if (char.IsDigit(sb[0]))
        {
            sb.Insert(0, '_');
        }

        return sb.ToString();
    }

    private static string EnsureUniqueName(string baseName, HashSet<string> used)
    {
        if (used.Add(baseName))
        {
            return baseName;
        }

        int suffix = 2;
        while (!used.Add($"{baseName}{suffix}"))
        {
            suffix++;
        }

        return $"{baseName}{suffix}";
    }

    private static bool IsScalar(JsonElement el) =>
        el.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False;

    private static string ScalarToString(JsonElement el) =>
        el.ValueKind == JsonValueKind.String ? (el.GetString() ?? string.Empty) : el.GetRawText();

    private static object ParseScalarXmlValue(string value)
    {
        if (bool.TryParse(value, out bool b)) return b;

        // Keep leading-zero strings (e.g. phone numbers / postal codes / IDs like "0532..." or "0042") as strings!
        if (value.Length > 1 && value[0] == '0' && value[1] != '.')
        {
            return value;
        }

        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l)) return l;
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && !double.IsInfinity(d) && !double.IsNaN(d))
        {
            return d;
        }

        return value;
    }

    private static string SanitizeXmlName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "Item";
        }

        var sb = new StringBuilder(raw.Length + 1);
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (i == 0)
            {
                if (char.IsLetter(c) || c == '_')
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('_');
                    if (char.IsDigit(c)) sb.Append(c);
                }
            }
            else
            {
                sb.Append(char.IsLetterOrDigit(c) || c is '_' or '-' or '.' ? c : '_');
            }
        }

        return sb.ToString();
    }

    private sealed class Utf8StringWriter(Encoding encoding) : StringWriter
    {
        public override Encoding Encoding => encoding;
    }
}
