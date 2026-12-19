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

public sealed class HubToolItem
{
    public required ITool Tool { get; init; }
    public string DisplayName => Tool.DisplayName;
    public string Subtitle => Tool.Subtitle;
    public string IconText => Tool.IconText;
    public string HotkeyDisplay => Tool.DefaultHotkey.DisplayText;
    public required Brush IconBackground { get; init; }
    public required Brush IconBorder { get; init; }
    public required Brush IconForeground { get; init; }

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        return Tool.DisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase)
               || Tool.Subtitle.Contains(query, StringComparison.CurrentCultureIgnoreCase)
               || Tool.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
               || Tool.SearchKeywords.Contains(query, StringComparison.CurrentCultureIgnoreCase)
               || Tool.DefaultHotkey.DisplayText.Contains(query, StringComparison.OrdinalIgnoreCase);
    }
}

public partial class HubWindow : Window
{
    private readonly List<HubToolItem> _allItems;
    private readonly AppSettings _settings;
    private readonly SettingsService _settingsService;
    private readonly Action<ITool> _onSelectTool;
    private readonly Action _onExit;

    private bool _allowRealClose;
    private DateTime _lastHiddenUtc = DateTime.MinValue;

    public HubWindow(
        IReadOnlyList<ITool> tools,
        HotkeyDefinition hubHotkey,
        AppSettings settings,
        SettingsService settingsService,
        Action<ITool> onSelectTool,
        Action onExit)
    {
        _settings = settings;
        _settingsService = settingsService;
        _onSelectTool = onSelectTool;
        _onExit = onExit;

        _allItems = tools.Select(CreateItem).ToList();

        InitializeComponent();

        Icon = AppIconProvider.GetWpfIcon();
        HubHotkeyText.Text = hubHotkey.DisplayText;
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
            FooterHintText.Text = "↑↓ Seç • Enter: Aç • Esc: Kapat";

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
        List<HubToolItem> filtered = _allItems
            .Where(item => item.Matches(trimmed))
            .ToList();

        ToolsListBox.ItemsSource = filtered;
        EmptySearchText.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (filtered.Count > 0)
        {
            ToolsListBox.SelectedIndex = 0;
        }
    }

    private void SyncSettingsUi()
    {
        StartupCheckBox.IsChecked = StartupManager.IsEnabled();
        StartupAlertCheckBox.IsChecked = _settings.ShowStartupNotification;
    }

    private void PositionBottomRight()
    {
        Rect workArea = SystemParameters.WorkArea;
        double width = ActualWidth > 0 ? ActualWidth : Width;
        double height = ActualHeight > 0 ? ActualHeight : Height;

        if (double.IsNaN(height) || height <= 0)
        {
            height = 260;
        }

        Left = workArea.Right - width;
        Top = workArea.Bottom - height;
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

    private static HubToolItem CreateItem(ITool tool)
    {
        Color accent = ParseColorOrDefault(tool.AccentHex, Color.FromRgb(79, 140, 255));
        var bg = new SolidColorBrush(Color.FromArgb(40, accent.R, accent.G, accent.B));
        var border = new SolidColorBrush(Color.FromArgb(110, accent.R, accent.G, accent.B));
        var fg = new SolidColorBrush(accent);
        bg.Freeze();
        border.Freeze();
        fg.Freeze();

        return new HubToolItem
        {
            Tool = tool,
            IconBackground = bg,
            IconBorder = border,
            IconForeground = fg
        };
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

    private void ToolsListBox_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // Ignore clicks on ScrollBar/Thumb or empty list space so scrolling doesn't accidentally launch a tool.
        if (FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is { DataContext: HubToolItem item })
        {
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
            FooterHintText.Text = "↑↓ Seç • Enter: Aç • Esc: Kapat";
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
            case Key.Down when ToolsListBox.Items.Count > 0:
                ToolsListBox.SelectedIndex = (ToolsListBox.SelectedIndex + 1) % ToolsListBox.Items.Count;
                ToolsListBox.ScrollIntoView(ToolsListBox.SelectedItem);
                e.Handled = true;
                break;

            case Key.Up when ToolsListBox.Items.Count > 0:
                int nextIndex = ToolsListBox.SelectedIndex <= 0
                    ? ToolsListBox.Items.Count - 1
                    : ToolsListBox.SelectedIndex - 1;
                ToolsListBox.SelectedIndex = nextIndex;
                ToolsListBox.ScrollIntoView(ToolsListBox.SelectedItem);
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

