using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Shortcut.Core;

namespace Shortcut.UI;

public abstract class HubListEntry
{
    public abstract bool IsCategoryHeader { get; }
}

public sealed class HubCategoryHeaderItem : HubListEntry
{
    private static readonly SolidColorBrush PinnedAccent = CreateFrozenBrush(251, 191, 36);
    private static readonly SolidColorBrush PinnedTitle = CreateFrozenBrush(253, 224, 71);
    private static readonly SolidColorBrush NormalAccent = CreateFrozenBrush(147, 197, 253);
    private static readonly SolidColorBrush NormalTitle = CreateFrozenBrush(156, 163, 175);

    public override bool IsCategoryHeader => true;
    public required string CategoryKey { get; init; }
    public required string Title { get; init; }
    public required string Icon { get; init; }
    public required bool IsCollapsed { get; init; }
    public bool IsPinnedGroup { get; init; }

    public string ChevronGlyph => IsCollapsed ? "▸" : "▾";
    public Brush AccentBrush => IsPinnedGroup ? PinnedAccent : NormalAccent;
    public Brush TitleBrush => IsPinnedGroup ? PinnedTitle : NormalTitle;

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

public sealed class HubToolItem : HubListEntry
{
    private static readonly SolidColorBrush PinnedStarBrush = CreateFrozenBrush(251, 191, 36);
    private static readonly SolidColorBrush UnpinnedStarBrush = CreateFrozenBrush(82, 91, 112);

    public override bool IsCategoryHeader => false;
    public required ITool Tool { get; init; }
    public string DisplayName => Tool.DisplayName;
    public string Subtitle => Tool.Subtitle;
    public string IconText => Tool.IconText;
    public string HotkeyDisplay => Tool.DefaultHotkey.DisplayText;
    public required Brush IconBackground { get; init; }
    public required Brush IconBorder { get; init; }
    public required Brush IconForeground { get; init; }
    public bool IsPinned { get; init; }

    public string PinGlyph => IsPinned ? "★" : "☆";
    public Brush PinBrush => IsPinned ? PinnedStarBrush : UnpinnedStarBrush;
    public string PinToolTip => IsPinned ? "Sabitlemeyi kaldır" : "Sabitlenenler bölümüne ekle";
    public string PinMenuHeader => IsPinned ? "☆ Sabitlemeyi Kaldır" : "★ Sabitlenenlere Ekle";

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        return Tool.DisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase)
               || Tool.Subtitle.Contains(query, StringComparison.CurrentCultureIgnoreCase)
               || Tool.Category.GetDisplayName().Contains(query, StringComparison.CurrentCultureIgnoreCase)
               || Tool.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
               || Tool.SearchKeywords.Contains(query, StringComparison.CurrentCultureIgnoreCase)
               || Tool.DefaultHotkey.DisplayText.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

public partial class HubWindow : Window
{
    private const string PinnedCategoryKey = "Pinned";
    private const double DefaultWindowHeight = 580;

    private static readonly ToolCategory[] CategoryOrder =
    [
        ToolCategory.Metinsel,
        ToolCategory.Gorsel,
        ToolCategory.Ekran,
        ToolCategory.Goruntuleyici
    ];

    private readonly IReadOnlyList<ITool> _allTools;
    private readonly Dictionary<string, (Brush Bg, Brush Border, Brush Fg)> _toolBrushes = new(StringComparer.OrdinalIgnoreCase);
    private readonly AppSettings _settings;
    private readonly SettingsService _settingsService;
    private readonly Action<ITool> _onSelectTool;
    private readonly Action _onExit;

    private static readonly SolidColorBrush UpdateNeutralBrush = CreateFrozenBrush(139, 147, 167);
    private static readonly SolidColorBrush UpdateReadyBrush = CreateFrozenBrush(147, 197, 253);
    private static readonly SolidColorBrush UpdateSuccessBrush = CreateFrozenBrush(74, 222, 128);
    private static readonly SolidColorBrush UpdateErrorBrush = CreateFrozenBrush(252, 165, 165);

    private bool _allowRealClose;
    private DateTime _lastHiddenUtc = DateTime.MinValue;
    private string? _lastSelectedToolId;
    private ReleaseUpdateInfo? _availableUpdate;
    private bool _isUpdateBusy;

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public event Action? Hidden;

    public HubWindow(
        IReadOnlyList<ITool> tools,
        HotkeyDefinition hubHotkey,
        AppSettings settings,
        SettingsService settingsService,
        Action<ITool> onSelectTool,
        Action onExit)
    {
        _allTools = tools;
        _settings = settings;
        _settingsService = settingsService;
        _onSelectTool = onSelectTool;
        _onExit = onExit;

        foreach (ITool tool in tools)
        {
            _toolBrushes[tool.Id] = BuildFrozenToolBrushes(tool.AccentHex);
        }

        InitializeComponent();

        Icon = AppIconProvider.GetWpfIcon();
        HubHotkeyText.Text = hubHotkey.DisplayText;
        CurrentVersionBadgeText.Text = UpdateService.FormatVersion(UpdateService.GetCurrentVersion());
        ApplyFilter(string.Empty);
    }

    public bool WasJustHiddenRecently =>
        (DateTime.UtcNow - _lastHiddenUtc).TotalMilliseconds < 220;

    public void Toggle()
    {
        if (IsVisible)
        {
            HidePopup();
            return;
        }

        ShowHub();
    }

    public void ShowHub(bool openSettings = false)
    {
        SyncSettingsUi();

        if (openSettings)
        {
            SettingsToggleButton.IsChecked = true;
            LauncherPanel.Visibility = Visibility.Collapsed;
            SettingsPanel.Visibility = Visibility.Visible;
            FooterHintText.Text = "Ayarlar • Esc: Kapat";
        }
        else
        {
            SettingsToggleButton.IsChecked = false;
            LauncherPanel.Visibility = Visibility.Visible;
            SettingsPanel.Visibility = Visibility.Collapsed;
            FooterHintText.Text = "↑↓ Seç • Enter: Aç • ★ Sabitle • Esc: Kapat";

            SearchTextBox.Text = string.Empty;
            ApplyFilter(string.Empty);
        }

        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

        UpdateLayout();
        PositionBottomRight();
        PlayEntranceAnimation();

        Activate();
        BringToForeground();

        if (!openSettings)
        {
            Dispatcher.BeginInvoke(() =>
            {
                SearchTextBox.Focus();
                Keyboard.Focus(SearchTextBox);
            });
        }
    }

    public void CloseForShutdown()
    {
        _allowRealClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowRealClose)
        {
            e.Cancel = true;
            HidePopup();
            return;
        }

        base.OnClosing(e);
    }

    private void HidePopup()
    {
        if (!IsVisible)
        {
            return;
        }

        _lastHiddenUtc = DateTime.UtcNow;
        Hide();
        Hidden?.Invoke();
    }

    private void LaunchSelectedTool()
    {
        if (ToolsListBox.SelectedItem is not HubToolItem item)
        {
            return;
        }

        HidePopup();
        Dispatcher.BeginInvoke(() => _onSelectTool(item.Tool));
    }

    private void ApplyFilter(string query)
    {
        string trimmed = query.Trim();
        bool isSearching = trimmed.Length > 0;

        var collapsedSet = new HashSet<string>(_settings.CollapsedCategories, StringComparer.OrdinalIgnoreCase);
        var pinnedSet = new HashSet<string>(_settings.PinnedToolIds, StringComparer.OrdinalIgnoreCase);

        var entries = new List<HubListEntry>();

        // 1. Pinned Favorites section (shown when not searching and at least 1 tool is pinned)
        if (!isSearching && _settings.PinnedToolIds.Count > 0)
        {
            var pinnedTools = new List<ITool>();
            foreach (string pinnedId in _settings.PinnedToolIds)
            {
                ITool? found = _allTools.FirstOrDefault(t => string.Equals(t.Id, pinnedId, StringComparison.OrdinalIgnoreCase));
                if (found is not null)
                {
                    pinnedTools.Add(found);
                }
            }

            if (pinnedTools.Count > 0)
            {
                bool pinnedCollapsed = collapsedSet.Contains(PinnedCategoryKey);
                entries.Add(new HubCategoryHeaderItem
                {
                    CategoryKey = PinnedCategoryKey,
                    Title = "Sabitlenenler",
                    Icon = "★",
                    IsCollapsed = pinnedCollapsed,
                    IsPinnedGroup = true
                });

                if (!pinnedCollapsed)
                {
                    foreach (ITool tool in pinnedTools)
                    {
                        entries.Add(CreateToolItem(tool, isPinned: true));
                    }
                }
            }
        }

        // 2. Categorized tools (temporarily unfolded during search without mutating saved collapse preferences)
        foreach (ToolCategory category in CategoryOrder)
        {
            List<HubToolItem> matching = _allTools
                .Where(t => t.Category == category)
                .Select(t => CreateToolItem(t, isPinned: pinnedSet.Contains(t.Id)))
                .Where(item => !isSearching || item.Matches(trimmed))
                .ToList();

            if (matching.Count == 0)
            {
                continue;
            }

            string key = category.GetStorageKey();
            bool isCollapsed = !isSearching && collapsedSet.Contains(key);

            entries.Add(new HubCategoryHeaderItem
            {
                CategoryKey = key,
                Title = category.GetDisplayName(),
                Icon = category.GetIcon(),
                IsCollapsed = isCollapsed,
                IsPinnedGroup = false
            });

            if (!isCollapsed)
            {
                entries.AddRange(matching);
            }
        }

        ToolsListBox.ItemsSource = entries;

        bool hasAnyMatch = entries.Count > 0;
        EmptySearchText.Visibility = hasAnyMatch ? Visibility.Collapsed : Visibility.Visible;

        // Restore previous tool selection if still visible, otherwise select the first visible tool card.
        HubToolItem? firstTool = entries.OfType<HubToolItem>().FirstOrDefault();
        HubToolItem? preserved = _lastSelectedToolId is not null
            ? entries.OfType<HubToolItem>().FirstOrDefault(i => string.Equals(i.Tool.Id, _lastSelectedToolId, StringComparison.OrdinalIgnoreCase))
            : null;

        ToolsListBox.SelectedItem = preserved ?? firstTool;
        UpdateFoldAllButtonVisual(entries, isSearching);
    }

    private void UpdateFoldAllButtonVisual(List<HubListEntry> entries, bool isSearching)
    {
        if (FoldAllButton is null)
        {
            return;
        }

        FoldAllButton.IsEnabled = !isSearching;
        bool anyExpanded = entries.OfType<HubCategoryHeaderItem>().Any(h => !h.IsCollapsed);
        FoldAllButton.Content = anyExpanded ? "⊟" : "⊞";
        FoldAllButton.ToolTip = anyExpanded ? "Tüm kategorileri katla" : "Tüm kategorileri aç";
    }

    private void ToggleCategoryCollapse(string categoryKey)
    {
        if (string.IsNullOrWhiteSpace(categoryKey))
        {
            return;
        }

        // While searching, clicking a header clears search or ignores fold mutation so saved prefs stay intact.
        if (!string.IsNullOrWhiteSpace(SearchTextBox.Text))
        {
            return;
        }

        int existingIndex = _settings.CollapsedCategories.FindIndex(k =>
            string.Equals(k, categoryKey, StringComparison.OrdinalIgnoreCase));

        if (existingIndex >= 0)
        {
            _settings.CollapsedCategories.RemoveAt(existingIndex);
        }
        else
        {
            _settings.CollapsedCategories.Add(categoryKey);
        }

        _settingsService.Save(_settings);
        ApplyFilter(SearchTextBox.Text);
    }

    private void TogglePinTool(ITool tool)
    {
        int existingIdx = _settings.PinnedToolIds.FindIndex(id =>
            string.Equals(id, tool.Id, StringComparison.OrdinalIgnoreCase));

        if (existingIdx >= 0)
        {
            _settings.PinnedToolIds.RemoveAt(existingIdx);
        }
        else
        {
            _settings.PinnedToolIds.Add(tool.Id);
            // Make sure Sabitlenenler is unfolded when the user pins their first tool!
            _settings.CollapsedCategories.RemoveAll(k =>
                string.Equals(k, PinnedCategoryKey, StringComparison.OrdinalIgnoreCase));
        }

        _lastSelectedToolId = tool.Id;
        _settingsService.Save(_settings);
        ApplyFilter(SearchTextBox.Text);
    }

    private HubToolItem CreateToolItem(ITool tool, bool isPinned)
    {
        (Brush bg, Brush border, Brush fg) = _toolBrushes[tool.Id];
        return new HubToolItem
        {
            Tool = tool,
            IconBackground = bg,
            IconBorder = border,
            IconForeground = fg,
            IsPinned = isPinned
        };
    }

    private static (Brush Bg, Brush Border, Brush Fg) BuildFrozenToolBrushes(string accentHex)
    {
        Color accent = ParseColorOrDefault(accentHex, Color.FromRgb(79, 140, 255));
        var bg = new SolidColorBrush(Color.FromArgb(40, accent.R, accent.G, accent.B));
        var border = new SolidColorBrush(Color.FromArgb(110, accent.R, accent.G, accent.B));
        var fg = new SolidColorBrush(accent);
        bg.Freeze();
        border.Freeze();
        fg.Freeze();
        return (bg, border, fg);
    }

    private void MoveToolSelection(int delta)
    {
        List<HubToolItem> visibleTools = ToolsListBox.Items.OfType<HubToolItem>().ToList();
        if (visibleTools.Count == 0)
        {
            return;
        }

        int currentIdx = ToolsListBox.SelectedItem is HubToolItem current
            ? visibleTools.IndexOf(current)
            : -1;

        int nextIdx;
        if (currentIdx < 0)
        {
            nextIdx = delta > 0 ? 0 : visibleTools.Count - 1;
        }
        else
        {
            nextIdx = (currentIdx + delta + visibleTools.Count) % visibleTools.Count;
        }

        HubToolItem target = visibleTools[nextIdx];
        _lastSelectedToolId = target.Tool.Id;
        ToolsListBox.SelectedItem = target;
        ToolsListBox.ScrollIntoView(target);
    }

    private void SyncSettingsUi()
    {
        StartupCheckBox.IsChecked = StartupManager.IsEnabled();
        StartupAlertCheckBox.IsChecked = _settings.ShowStartupNotification;
        AutoUpdateCheckBox.IsChecked = _settings.AutoCheckUpdates;
    }

    public void NotifyAvailableUpdate(ReleaseUpdateInfo update)
    {
        _availableUpdate = update;
        UpdateBadgeDot.Visibility = Visibility.Visible;

        string sizePart = update.AssetSizeBytes > 0
            ? $" ({update.AssetSizeBytes / (1024.0 * 1024.0):F1} MB)"
            : string.Empty;

        UpdateStatusText.Foreground = UpdateReadyBrush;
        UpdateStatusText.Text = $"Yeni sürüm hazır: {UpdateService.FormatVersion(update.LatestVersion)}{sizePart}";
        InstallUpdateButton.Content = $"⬇ Güncelle ({UpdateService.FormatVersion(update.LatestVersion)})";
        InstallUpdateButton.Visibility = Visibility.Visible;
        ReleaseNotesButton.Visibility = Visibility.Visible;
    }

    private void PositionBottomRight()
    {
        Rect workArea = SystemParameters.WorkArea;
        double width = ActualWidth > 0 ? ActualWidth : Width;
        double targetHeight = Math.Min(DefaultWindowHeight, Math.Max(340, workArea.Height - 24));

        if (Math.Abs(Height - targetHeight) > 0.5)
        {
            Height = targetHeight;
        }

        Left = workArea.Right - width;
        Top = workArea.Bottom - targetHeight;
    }

    private void PlayEntranceAnimation()
    {
        Opacity = 1;

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };

        var slide = new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        AnimatedContainer.BeginAnimation(OpacityProperty, fade);
        SlideTransform.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    private void BringToForeground()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            SetForegroundWindow(hwnd);
        }
    }

    private static Color ParseColorOrDefault(string hex, Color fallback)
    {
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            return fallback;
        }
    }

    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchTextBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        ApplyFilter(SearchTextBox.Text);
    }

    private void FoldAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(SearchTextBox.Text))
        {
            return;
        }

        List<HubCategoryHeaderItem> headers = ToolsListBox.Items.OfType<HubCategoryHeaderItem>().ToList();
        bool anyExpanded = headers.Any(h => !h.IsCollapsed);

        _settings.CollapsedCategories.Clear();
        if (anyExpanded)
        {
            foreach (HubCategoryHeaderItem header in headers)
            {
                _settings.CollapsedCategories.Add(header.CategoryKey);
            }
        }

        _settingsService.Save(_settings);
        ApplyFilter(string.Empty);
    }

    private void PinStarButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Stop ListBoxItem from changing selection / treating star click as card launch.
        e.Handled = true;
        if (sender is Button { Tag: HubToolItem item })
        {
            TogglePinTool(item.Tool);
        }
    }

    private void PinStarButton_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void PinStarButton_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
    }

    private void TogglePinMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: HubToolItem item })
        {
            TogglePinTool(item.Tool);
        }
    }

    private void ToolsListBox_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // Ignore clicks on ScrollBar/Thumb, pin star button, or empty list space.
        if (FindAncestor<Button>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        ListBoxItem? row = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (row is null)
        {
            return;
        }

        if (row.DataContext is HubCategoryHeaderItem header)
        {
            e.Handled = true;
            ToggleCategoryCollapse(header.CategoryKey);
            return;
        }

        if (row.DataContext is HubToolItem item)
        {
            _lastSelectedToolId = item.Tool.Id;
            ToolsListBox.SelectedItem = item;
            LaunchSelectedTool();
        }
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private void SettingsToggleButton_Click(object sender, RoutedEventArgs e)
    {
        bool showSettings = SettingsToggleButton.IsChecked == true;
        if (showSettings)
        {
            SyncSettingsUi();
            LauncherPanel.Visibility = Visibility.Collapsed;
            SettingsPanel.Visibility = Visibility.Visible;
            FooterHintText.Text = "Ayarlar • Esc: Kapat";
        }
        else
        {
            SettingsPanel.Visibility = Visibility.Collapsed;
            LauncherPanel.Visibility = Visibility.Visible;
            FooterHintText.Text = "↑↓ Seç • Enter: Aç • ★ Sabitle • Esc: Kapat";
            SearchTextBox.Focus();
        }
    }

    private void StartupCheckBox_Click(object sender, RoutedEventArgs e)
    {
        bool desired = StartupCheckBox.IsChecked == true;
        if (!StartupManager.SetEnabled(desired))
        {
            StartupCheckBox.IsChecked = StartupManager.IsEnabled();
        }
    }

    private void StartupAlertCheckBox_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowStartupNotification = StartupAlertCheckBox.IsChecked == true;
        _settingsService.Save(_settings);
    }

    private void AutoUpdateCheckBox_Click(object sender, RoutedEventArgs e)
    {
        _settings.AutoCheckUpdates = AutoUpdateCheckBox.IsChecked == true;
        _settingsService.Save(_settings);
    }

    private async void CheckUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isUpdateBusy)
        {
            return;
        }

        _isUpdateBusy = true;
        CheckUpdateButton.IsEnabled = false;
        InstallUpdateButton.IsEnabled = false;
        UpdateProgressBar.Visibility = Visibility.Collapsed;
        UpdateStatusText.Foreground = UpdateNeutralBrush;
        UpdateStatusText.Text = "Güncellemeler kontrol ediliyor...";

        try
        {
            UpdateCheckResult result = await UpdateService.CheckForUpdatesAsync();
            if (!result.Succeeded)
            {
                UpdateStatusText.Foreground = UpdateErrorBrush;
                UpdateStatusText.Text = result.ErrorMessage ?? "Güncelleme kontrol edilemedi.";
                return;
            }

            if (result.HasUpdate && result.Update is not null)
            {
                NotifyAvailableUpdate(result.Update);
            }
            else
            {
                _availableUpdate = null;
                UpdateBadgeDot.Visibility = Visibility.Collapsed;
                InstallUpdateButton.Visibility = Visibility.Collapsed;
                ReleaseNotesButton.Visibility = Visibility.Collapsed;
                UpdateStatusText.Foreground = UpdateSuccessBrush;
                UpdateStatusText.Text = $"Güncel sürümü kullanıyorsunuz ({UpdateService.FormatVersion(result.CurrentVersion)}) ✓";
            }
        }
        finally
        {
            _isUpdateBusy = false;
            CheckUpdateButton.IsEnabled = true;
            InstallUpdateButton.IsEnabled = true;
        }
    }

    private async void InstallUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isUpdateBusy || _availableUpdate is null)
        {
            return;
        }

        if (!UpdateService.CanSelfReplaceCurrentExecutable(out string? devReason))
        {
            UpdateStatusText.Foreground = UpdateErrorBrush;
            UpdateStatusText.Text = devReason ?? "Bu ortamda otomatik güncelleme desteklenmiyor.";
            ReleaseNotesButton.Visibility = Visibility.Visible;
            return;
        }

        _isUpdateBusy = true;
        CheckUpdateButton.IsEnabled = false;
        InstallUpdateButton.IsEnabled = false;
        UpdateProgressBar.Value = 0;
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateStatusText.Foreground = UpdateReadyBrush;
        UpdateStatusText.Text = $"İndiriliyor ({UpdateService.FormatVersion(_availableUpdate.LatestVersion)})... %0";

        try
        {
            var progress = new Progress<double>(ratio =>
            {
                int pct = (int)Math.Round(ratio * 100);
                UpdateProgressBar.Value = pct;
                UpdateStatusText.Text = $"İndiriliyor ({UpdateService.FormatVersion(_availableUpdate.LatestVersion)})... %{pct}";
            });

            string downloadedPath = await UpdateService.DownloadUpdateAsync(_availableUpdate, progress);
            UpdateStatusText.Text = "Güncelleme uygulanıyor, Shortcut yeniden başlatılacak...";

            if (UpdateService.LaunchSelfReplaceHelper(downloadedPath, out string? launchErr))
            {
                _onExit();
                return;
            }

            UpdateStatusText.Foreground = UpdateErrorBrush;
            UpdateStatusText.Text = launchErr ?? "Güncelleme başlatılamadı.";
        }
        catch (Exception ex)
        {
            UpdateStatusText.Foreground = UpdateErrorBrush;
            UpdateStatusText.Text = $"İndirme hatası: {ex.Message}";
        }
        finally
        {
            _isUpdateBusy = false;
            CheckUpdateButton.IsEnabled = true;
            InstallUpdateButton.IsEnabled = true;
            UpdateProgressBar.Visibility = Visibility.Collapsed;
        }
    }

    private void ReleaseNotesButton_Click(object sender, RoutedEventArgs e) =>
        UpdateService.OpenReleasePage(_availableUpdate?.ReleasePageUrl);

    private void ExitButton_Click(object sender, RoutedEventArgs e)
    {
        HidePopup();
        _onExit();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (SettingsToggleButton.IsChecked == true)
            {
                SettingsToggleButton.IsChecked = false;
                SettingsToggleButton_Click(SettingsToggleButton, new RoutedEventArgs());
                return;
            }

            if (!string.IsNullOrEmpty(SearchTextBox.Text))
            {
                SearchTextBox.Text = string.Empty;
                return;
            }

            HidePopup();
            return;
        }

        if (SettingsToggleButton.IsChecked == true)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Down:
                MoveToolSelection(+1);
                e.Handled = true;
                break;

            case Key.Up:
                MoveToolSelection(-1);
                e.Handled = true;
                break;

            case Key.Enter when ToolsListBox.SelectedItem is HubToolItem:
                e.Handled = true;
                LaunchSelectedTool();
                break;
        }
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        HidePopup();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsVisible)
        {
            PositionBottomRight();
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
