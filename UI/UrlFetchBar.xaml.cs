using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Shortcut.Core;

namespace Shortcut.UI;

public partial class UrlFetchBar : UserControl
{
    private static readonly SolidColorBrush LoadingBrush = CreateFrozenBrush(147, 197, 253);
    private static readonly SolidColorBrush ErrorBrush = CreateFrozenBrush(252, 165, 165);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var bsh = new SolidColorBrush(Color.FromRgb(r, g, b));
        bsh.Freeze();
        return bsh;
    }

    private CancellationTokenSource? _fetchCts;
    private bool _isFetching;
    private bool _openedFromEditorHint;

    public static readonly DependencyProperty ViewerKindProperty = DependencyProperty.Register(
        nameof(ViewerKind),
        typeof(UrlViewerKind),
        typeof(UrlFetchBar),
        new PropertyMetadata(UrlViewerKind.Json));

    public UrlViewerKind ViewerKind
    {
        get => (UrlViewerKind)GetValue(ViewerKindProperty);
        set => SetValue(ViewerKindProperty, value);
    }

    public string? LastFetchedUrl { get; private set; }

    public event Action<UrlFetchResult>? ContentFetched;
    public event Action? Closed;

    public UrlFetchBar()
    {
        InitializeComponent();
        RefreshHistoryButtonVisibility();
        Unloaded += (_, _) => CancelOngoingFetch();
    }

    private void RefreshHistoryButtonVisibility()
    {
        IReadOnlyList<string> recent = UrlContentFetcher.GetRecentUrls();
        HistoryButton.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ToggleOpen(string? prefillUrl = null)
    {
        if (Visibility == Visibility.Visible && string.IsNullOrEmpty(prefillUrl))
        {
            CloseBar();
            return;
        }

        OpenAndFocus(prefillUrl);
    }

    public void OpenAndFocus(string? prefillUrl = null)
    {
        if (!string.IsNullOrWhiteSpace(prefillUrl))
        {
            UrlTextBox.Text = prefillUrl.Trim();
        }
        else if (string.IsNullOrWhiteSpace(UrlTextBox.Text))
        {
            try
            {
                if (Clipboard.ContainsText())
                {
                    string clip = Clipboard.GetText();
                    if (UrlContentFetcher.LooksLikeHttpUrl(clip))
                    {
                        UrlTextBox.Text = clip.Trim();
                    }
                }
            }
            catch
            {
                // Ignore clipboard read issues.
            }
        }

        StatusText.Visibility = Visibility.Collapsed;
        Visibility = Visibility.Visible;
        _openedFromEditorHint = false;
        RefreshHistoryButtonVisibility();

        Dispatcher.BeginInvoke(() =>
        {
            UrlTextBox.Focus();
            UrlTextBox.SelectAll();
        });
    }

    /// <summary>
    /// Non-intrusively opens the bar when the user pastes an http(s):// URL directly into the editor,
    /// without stealing focus or making unexpected network requests.
    /// </summary>
    public void OfferDetectedUrl(string detectedUrl)
    {
        if (_isFetching)
        {
            return;
        }

        _openedFromEditorHint = true;
        UrlTextBox.Text = detectedUrl.Trim();
        StatusText.Foreground = LoadingBrush;
        StatusText.Text = "Bağlantı algılandı — içeriği çekmek için 'Getir'e tıklayın.";
        StatusText.Visibility = Visibility.Visible;
        Visibility = Visibility.Visible;
    }

    public void DismissDetectedUrlHint()
    {
        if (_openedFromEditorHint && !_isFetching)
        {
            _openedFromEditorHint = false;
            Visibility = Visibility.Collapsed;
            StatusText.Visibility = Visibility.Collapsed;
        }
    }

    public void CloseBar()
    {
        CancelOngoingFetch();
        _openedFromEditorHint = false;
        Visibility = Visibility.Collapsed;
        StatusText.Visibility = Visibility.Collapsed;
        Closed?.Invoke();
    }

    public void ResetSourceUrl() => LastFetchedUrl = null;

    public async Task FetchUrlAsync(string url)
    {
        UrlTextBox.Text = url.Trim();
        Visibility = Visibility.Visible;
        await StartFetchAsync();
    }

    private void CancelOngoingFetch()
    {
        try
        {
            _fetchCts?.Cancel();
            _fetchCts?.Dispose();
        }
        catch
        {
            // Ignore disposal issues.
        }
        finally
        {
            _fetchCts = null;
        }
    }

    private async Task StartFetchAsync()
    {
        if (_isFetching)
        {
            CancelOngoingFetch();
            return;
        }

        string rawUrl = UrlTextBox.Text.Trim();
        _openedFromEditorHint = false;
        _isFetching = true;
        _fetchCts = new CancellationTokenSource();
        CancellationToken token = _fetchCts.Token;

        FetchButton.Content = "Durdur";
        StatusText.Foreground = LoadingBrush;
        StatusText.Text = "Bağlantıdan içerik getiriliyor...";
        StatusText.Visibility = Visibility.Visible;

        try
        {
            UrlFetchResult result = await UrlContentFetcher.FetchAsync(rawUrl, ViewerKind, token);
            if (!result.Succeeded)
            {
                StatusText.Foreground = ErrorBrush;
                StatusText.Text = result.ErrorMessage ?? "İçerik alınamadı.";
                StatusText.Visibility = Visibility.Visible;
                return;
            }

            LastFetchedUrl = result.FinalUrl;
            UrlContentFetcher.RecordRecentUrl(result.FinalUrl);
            RefreshHistoryButtonVisibility();
            UrlTextBox.Text = result.FinalUrl;
            StatusText.Visibility = Visibility.Collapsed;
            Visibility = Visibility.Collapsed;
            ContentFetched?.Invoke(result);
        }
        finally
        {
            _isFetching = false;
            FetchButton.Content = "Getir";
            _fetchCts?.Dispose();
            _fetchCts = null;
        }
    }

    private void UrlTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UrlPlaceholder.Visibility = string.IsNullOrEmpty(UrlTextBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UrlTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = StartFetchAsync();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseBar();
        }
    }

    private void FetchButton_Click(object sender, RoutedEventArgs e) => _ = StartFetchAsync();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => CloseBar();

    private void HistoryButton_Click(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<string> recent = UrlContentFetcher.GetRecentUrls();
        if (recent.Count == 0)
        {
            return;
        }

        HistoryListBox.SelectedItem = null;
        HistoryListBox.ItemsSource = recent;
        HistoryPopup.IsOpen = !HistoryPopup.IsOpen;
    }

    private void HistoryListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HistoryListBox.SelectedItem is string url && !string.IsNullOrWhiteSpace(url))
        {
            HistoryPopup.IsOpen = false;
            UrlTextBox.Text = url;
            _ = StartFetchAsync();
        }
    }
}
