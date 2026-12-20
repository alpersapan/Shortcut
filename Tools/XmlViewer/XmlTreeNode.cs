using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Shortcut.Tools.XmlViewer;

public enum XmlTreeNodeKind
{
    Element,
    Comment,
    CData
}

public sealed record XmlAttributeItem(string Name, string Value);

public sealed class XmlTreeNode : INotifyPropertyChanged
{
    private bool _isExpanded = true;
    private bool _isSelected;
    private bool _isMatch;
    private bool _isVisible = true;

    private string? _rawXml;
    private Func<string>? _rawXmlFactory;

    public XmlTreeNodeKind Kind { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Value { get; init; }
    public string XPath { get; init; } = string.Empty;

    public string RawXml
    {
        get => _rawXml ??= _rawXmlFactory?.Invoke() ?? string.Empty;
        init => _rawXml = value;
    }

    internal Func<string>? RawXmlFactory
    {
        init => _rawXmlFactory = value;
    }

    internal XElement? SourceElement { get; init; }

    public IReadOnlyList<XmlAttributeItem> Attributes { get; init; } = [];
    public ObservableCollection<XmlTreeNode> Children { get; init; } = [];

    public bool IsElement => Kind == XmlTreeNodeKind.Element;
    public bool IsComment => Kind == XmlTreeNodeKind.Comment;
    public bool IsCData => Kind == XmlTreeNodeKind.CData;
    public bool HasAttributes => Attributes.Count > 0;
    public bool HasValue => !string.IsNullOrEmpty(Value);
    public bool HasChildren => Children.Count > 0;
    public string ChildCountBadge => Children.Count > 0 ? $"({Children.Count})" : string.Empty;

    public string CopyableValue =>
        !string.IsNullOrEmpty(Value) ? Value : RawXml;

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

