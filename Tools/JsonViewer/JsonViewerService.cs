using System.Collections.ObjectModel;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Shortcut.Tools.JsonViewer;

public sealed record JsonParseResult(
    bool IsValid,
    bool IsEmpty,
    JsonTreeNode? RootNode,
    int NodeCount,
    int PropertyCount,
    string? ErrorMessage = null,
    long? ErrorLine = null,
    long? ErrorPosition = null);

public static class JsonViewerService
{
    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow
    };

    private static readonly JsonSerializerOptions PrettyOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonSerializerOptions MinifyOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static JsonParseResult Parse(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return new JsonParseResult(true, true, null, 0, 0);
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(rawJson, ParseOptions);
            int nodeCount = 0;
            int propertyCount = 0;

            JsonTreeNode root = BuildNode(
                doc.RootElement,
                key: string.Empty,
                jsonPath: "$",
                depth: 0,
                ref nodeCount,
                ref propertyCount);

            return new JsonParseResult(
                IsValid: true,
                IsEmpty: false,
                RootNode: root,
                NodeCount: nodeCount,
                PropertyCount: propertyCount);
        }
        catch (JsonException ex)
        {
            return new JsonParseResult(
                IsValid: false,
                IsEmpty: false,
                RootNode: null,
                NodeCount: 0,
                PropertyCount: 0,
                ErrorMessage: ex.Message,
                ErrorLine: ex.LineNumber.HasValue ? ex.LineNumber.Value + 1 : null,
                ErrorPosition: ex.BytePositionInLine.HasValue ? ex.BytePositionInLine.Value + 1 : null);
        }
        catch (Exception ex)
        {
            return new JsonParseResult(
                IsValid: false,
                IsEmpty: false,
                RootNode: null,
                NodeCount: 0,
                PropertyCount: 0,
                ErrorMessage: ex.Message);
        }
    }

    public static string FormatPretty(string rawJson)
    {
        using JsonDocument doc = JsonDocument.Parse(rawJson, ParseOptions);
        return JsonSerializer.Serialize(doc.RootElement, PrettyOptions);
    }

    public static string Minify(string rawJson)
    {
        using JsonDocument doc = JsonDocument.Parse(rawJson, ParseOptions);
        return JsonSerializer.Serialize(doc.RootElement, MinifyOptions);
    }

    public static int ApplySearch(JsonTreeNode? root, string? query)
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

    public static void SetExpandedRecursive(JsonTreeNode? node, bool isExpanded)
    {
        if (node is null)
        {
            return;
        }

        node.IsExpanded = isExpanded;
        foreach (JsonTreeNode child in node.Children)
        {
            SetExpandedRecursive(child, isExpanded);
        }
    }

    private static JsonTreeNode BuildNode(
        JsonElement element,
        string key,
        string jsonPath,
        int depth,
        ref int nodeCount,
        ref int propertyCount)
    {
        nodeCount++;

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
            {
                var children = new ObservableCollection<JsonTreeNode>();
                int count = 0;
                foreach (JsonProperty prop in element.EnumerateObject())
                {
                    count++;
                    propertyCount++;
                    string childPath = AppendPropertyPath(jsonPath, prop.Name);
                    children.Add(BuildNode(prop.Value, prop.Name, childPath, depth + 1, ref nodeCount, ref propertyCount));
                }

                JsonTreeNode? created = null;
                created = new JsonTreeNode
                {
                    Kind = JsonTreeNodeKind.Object,
                    Key = key,
                    ValueDisplay = count == 0 ? "{ }" : $"{{ {count} alan }}",
                    JsonPath = jsonPath,
                    RawJsonFactory = () => SerializeTreeNodePretty(created!),
                    Children = children,
                    IsExpanded = depth < 3
                };
                return created;
            }

            case JsonValueKind.Array:
            {
                var children = new ObservableCollection<JsonTreeNode>();
                int index = 0;
                foreach (JsonElement item in element.EnumerateArray())
                {
                    string childPath = $"{jsonPath}[{index}]";
                    children.Add(BuildNode(item, $"[{index}]", childPath, depth + 1, ref nodeCount, ref propertyCount));
                    index++;
                }

                JsonTreeNode? created = null;
                created = new JsonTreeNode
                {
                    Kind = JsonTreeNodeKind.Array,
                    Key = key,
                    ValueDisplay = index == 0 ? "[ ]" : $"[ {index} öğe ]",
                    JsonPath = jsonPath,
                    RawJsonFactory = () => SerializeTreeNodePretty(created!),
                    Children = children,
                    IsExpanded = depth < 3
                };
                return created;
            }

            case JsonValueKind.String:
            {
                string value = element.GetString() ?? string.Empty;
                string rawText = element.GetRawText();
                return new JsonTreeNode
                {
                    Kind = JsonTreeNodeKind.String,
                    Key = key,
                    ValueDisplay = $"\"{value}\"",
                    CopyableValue = value,
                    JsonPath = jsonPath,
                    RawJson = rawText,
                    IsExpanded = false
                };
            }

            case JsonValueKind.Number:
            {
                string raw = element.GetRawText();
                return new JsonTreeNode
                {
                    Kind = JsonTreeNodeKind.Number,
                    Key = key,
                    ValueDisplay = raw,
                    CopyableValue = raw,
                    JsonPath = jsonPath,
                    RawJson = raw,
                    IsExpanded = false
                };
            }

            case JsonValueKind.True:
            case JsonValueKind.False:
            {
                string raw = element.GetRawText();
                return new JsonTreeNode
                {
                    Kind = JsonTreeNodeKind.Boolean,
                    Key = key,
                    ValueDisplay = raw,
                    CopyableValue = raw,
                    JsonPath = jsonPath,
                    RawJson = raw,
                    IsExpanded = false
                };
            }

            default:
                return new JsonTreeNode
                {
                    Kind = JsonTreeNodeKind.Null,
                    Key = key,
                    ValueDisplay = "null",
                    CopyableValue = "null",
                    JsonPath = jsonPath,
                    RawJson = "null",
                    IsExpanded = false
                };
        }
    }

    private static string SerializeTreeNodePretty(JsonTreeNode root)
    {
        using var ms = new System.IO.MemoryStream();
        using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions
        {
            Indented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }))
        {
            WriteTreeNode(writer, root);
        }

        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void WriteTreeNode(Utf8JsonWriter writer, JsonTreeNode node)
    {
        switch (node.Kind)
        {
            case JsonTreeNodeKind.Object:
                writer.WriteStartObject();
                foreach (JsonTreeNode child in node.Children)
                {
                    writer.WritePropertyName(child.Key);
                    WriteTreeNode(writer, child);
                }

                writer.WriteEndObject();
                break;

            case JsonTreeNodeKind.Array:
                writer.WriteStartArray();
                foreach (JsonTreeNode child in node.Children)
                {
                    WriteTreeNode(writer, child);
                }

                writer.WriteEndArray();
                break;

            case JsonTreeNodeKind.String:
                writer.WriteStringValue(node.CopyableValue);
                break;

            case JsonTreeNodeKind.Number:
            case JsonTreeNodeKind.Boolean:
                writer.WriteRawValue(node.RawJson, skipInputValidation: true);
                break;

            default:
                writer.WriteNullValue();
                break;
        }
    }

    private static string AppendPropertyPath(string parentPath, string propertyName)
    {
        if (IsSimpleIdentifier(propertyName))
        {
            return $"{parentPath}.{propertyName}";
        }

        string escaped = propertyName.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $"{parentPath}[\"{escaped}\"]";
    }

    private static bool IsSimpleIdentifier(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        if (!(char.IsLetter(name[0]) || name[0] == '_' || name[0] == '$'))
        {
            return false;
        }

        for (int i = 1; i < name.Length; i++)
        {
            char c = name[i];
            if (!(char.IsLetterOrDigit(c) || c == '_' || c == '$'))
            {
                return false;
            }
        }

        return true;
    }

    private static void ResetSearch(JsonTreeNode node)
    {
        node.IsMatch = false;
        node.IsVisible = true;
        foreach (JsonTreeNode child in node.Children)
        {
            ResetSearch(child);
        }
    }

    private static bool FilterNode(JsonTreeNode node, string query, ref int matchCount)
    {
        bool selfMatches = NodeMatches(node, query);
        if (selfMatches)
        {
            matchCount++;
        }

        bool anyChildMatches = false;
        foreach (JsonTreeNode child in node.Children)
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

    private static bool NodeMatches(JsonTreeNode node, string query)
    {
        if (!string.IsNullOrEmpty(node.Key) &&
            node.Key.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!node.IsContainer &&
            node.CopyableValue.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }
}

