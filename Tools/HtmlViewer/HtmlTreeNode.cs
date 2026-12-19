using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Shortcut.Tools.HtmlViewer;

public enum HtmlTreeNodeKind
{
    Doctype,
    Element,
    Comment,
    Text
}

public sealed record HtmlAttributeItem(string Name, string? Value, bool IsBoolean = false)
{
    public bool HasValue => !IsBoolean && Value is not null;
}

public sealed class HtmlTreeNode : INotifyPropertyChanged
{
    private bool _isExpanded = true;
    private bool _isSelected;
    private bool _isMatch;
    private bool _isVisible = true;

    private string? _rawHtml;
    private Func<string>? _rawHtmlFactory;

    public HtmlTreeNodeKind Kind { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Value { get; set; }
    public string CssSelector { get; set; } = string.Empty;

    public string RawHtml
    {
        get => _rawHtml ??= _rawHtmlFactory?.Invoke() ?? string.Empty;
        set => _rawHtml = value;
    }

    internal Func<string>? RawHtmlFactory
    {
        set => _rawHtmlFactory = value;
    }

    public bool IsVoidElement { get; init; }
    public IReadOnlyList<HtmlAttributeItem> Attributes { get; init; } = [];
    public ObservableCollection<HtmlTreeNode> Children { get; init; } = [];

    public bool IsElement => Kind == HtmlTreeNodeKind.Element;
    public bool IsComment => Kind == HtmlTreeNodeKind.Comment;
    public bool IsDoctype => Kind == HtmlTreeNodeKind.Doctype;
    public bool IsText => Kind == HtmlTreeNodeKind.Text;
    public bool HasAttributes => Attributes.Count > 0;
    public bool HasValue => !string.IsNullOrEmpty(Value);
    public bool HasChildren => Children.Count > 0;
    public string ChildCountBadge => Children.Count > 0 ? $"({Children.Count})" : string.Empty;

    public string CopyableValue =>
        !string.IsNullOrEmpty(Value) ? Value : RawHtml;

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

