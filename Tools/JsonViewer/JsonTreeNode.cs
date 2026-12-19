using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Shortcut.Tools.JsonViewer;

public enum JsonTreeNodeKind
{
    Object,
    Array,
    String,
    Number,
    Boolean,
    Null
}

public sealed class JsonTreeNode : INotifyPropertyChanged
{
    private bool _isExpanded = true;
    private bool _isSelected;
    private bool _isMatch;
    private bool _isVisible = true;

    private string? _rawJson;
    private Func<string>? _rawJsonFactory;
    private string? _copyableValue;

    public JsonTreeNodeKind Kind { get; init; }
    public string Key { get; init; } = string.Empty;
    public string ValueDisplay { get; init; } = string.Empty;

    public string CopyableValue
    {
        get => _copyableValue ?? RawJson;
        init => _copyableValue = value;
    }

    public string JsonPath { get; init; } = "$";

    public string RawJson
    {
        get => _rawJson ??= _rawJsonFactory?.Invoke() ?? string.Empty;
        init => _rawJson = value;
    }

    internal Func<string>? RawJsonFactory
    {
        init => _rawJsonFactory = value;
    }

    public ObservableCollection<JsonTreeNode> Children { get; init; } = [];

    public bool HasKey => !string.IsNullOrEmpty(Key);
    public bool IsContainer => Kind is JsonTreeNodeKind.Object or JsonTreeNodeKind.Array;
    public bool IsString => Kind == JsonTreeNodeKind.String;
    public bool IsNumber => Kind == JsonTreeNodeKind.Number;
    public bool IsBoolean => Kind == JsonTreeNodeKind.Boolean;
    public bool IsNull => Kind == JsonTreeNodeKind.Null;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            OnPropertyChanged();
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public bool IsMatch
    {
        get => _isMatch;
        set
        {
            if (_isMatch == value) return;
            _isMatch = value;
            OnPropertyChanged();
        }
    }

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible == value) return;
            _isVisible = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

