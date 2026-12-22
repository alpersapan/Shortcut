using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Shortcut.Core;

namespace Shortcut.Tools.TextExpander;

public sealed class SnippetListItem
{
    private static readonly SolidColorBrush ActiveDot = CreateFrozenBrush(34, 211, 238);
    private static readonly SolidColorBrush InactiveDot = CreateFrozenBrush(107, 114, 128);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public required TextSnippet Snippet { get; init; }
    public string TriggerDisplay => string.IsNullOrWhiteSpace(Snippet.Trigger) ? "(kısa kod yok)" : Snippet.Trigger;
    public string UsageBadge => Snippet.UsageCount > 0 ? $"{Snippet.UsageCount}×" : string.Empty;
    public Brush StatusDotBrush => Snippet.IsEnabled ? ActiveDot : InactiveDot;

    public string ContentPreview
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Snippet.Content))
            {
                return "(boş)";
            }

            string singleLine = Snippet.Content.Replace("\r\n", " ↵ ").Replace("\n", " ↵ ").Trim();
            return singleLine.Length > 48 ? singleLine[..48] + "…" : singleLine;
        }
    }
}

public partial class TextExpanderView : UserControl
{
    private static readonly JsonSerializerOptions ExportJsonOptions = new() { WriteIndented = true };

    private readonly IToolHost _host;
    private readonly AppSettings _settings;
    private readonly SettingsService _settingsService;
    private readonly TextExpanderEngine _engine;
    private readonly DispatcherTimer _feedbackTimer;

    private TextSnippet? _selectedSnippet;
    private bool _suppressFieldEvents;

    public TextExpanderView(
        IToolHost host,
        AppSettings settings,
        SettingsService settingsService,
        TextExpanderEngine engine)
    {
        _host = host;
        _settings = settings;
        _settingsService = settingsService;
        _engine = engine;

        InitializeComponent();

        _feedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _feedbackTimer.Tick += (_, _) =>
        {
            _feedbackTimer.Stop();
            FeedbackText.Text = string.Empty;
        };

        _engine.SnippetExpanded += _ => Dispatcher.BeginInvoke(() => RefreshList(preserveSelection: true, reloadEditor: false));

        SyncMasterToggleUi();
        RefreshList(preserveSelection: false);
    }

    public void OnShown()
    {
        SyncMasterToggleUi();
        RefreshList(preserveSelection: true);
        UpdatePreview();
    }

    public bool HandleKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _engine.IsSuppressedByEditor = false;
            _host.RequestClose();
            return true;
        }

        return false;
    }

    private void SyncMasterToggleUi()
    {
        bool enabled = _settings.TextExpander.IsEnabled;
        MasterEnabledCheckBox.IsChecked = enabled;
        MasterStatusText.Text = enabled ? "Genişletici Aktif" : "Duraklatıldı";
        MasterStatusText.Foreground = new SolidColorBrush(
            enabled ? Color.FromRgb(103, 232, 249) : Color.FromRgb(156, 163, 175));

        _suppressFieldEvents = true;
        try
        {
            string excludedCsv = string.Join(", ", _settings.TextExpander.ExcludedProcesses);
            if (!string.Equals(ExcludedAppsTextBox.Text, excludedCsv, StringComparison.Ordinal))
            {
                ExcludedAppsTextBox.Text = excludedCsv;
            }

            ExcludedAppsPlaceholder.Visibility = string.IsNullOrEmpty(ExcludedAppsTextBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        finally
        {
            _suppressFieldEvents = false;
        }
    }

    private void RefreshList(bool preserveSelection, bool reloadEditor = true)
    {
        string? selectedId = preserveSelection ? _selectedSnippet?.Id : null;
        string query = SearchTextBox.Text?.Trim() ?? string.Empty;

        List<SnippetListItem> items = _settings.TextExpander.Snippets
            .Where(s => s is not null && (string.IsNullOrEmpty(query)
                        || (s.Trigger ?? string.Empty).Contains(query, StringComparison.CurrentCultureIgnoreCase)
                        || (s.Content ?? string.Empty).Contains(query, StringComparison.CurrentCultureIgnoreCase)))
            .Select(s => new SnippetListItem { Snippet = s })
            .ToList();

        _suppressFieldEvents = true;
        try
        {
            SnippetsListBox.ItemsSource = items;

            SnippetListItem? match = selectedId is not null
                ? items.FirstOrDefault(i => i.Snippet.Id == selectedId)
                : null;

            if (reloadEditor)
            {
                SnippetsListBox.SelectedItem = match ?? items.FirstOrDefault();
                LoadSelectedSnippetIntoEditor((SnippetsListBox.SelectedItem as SnippetListItem)?.Snippet);
            }
            else
            {
                // Preserve null selection if the edited snippet no longer matches the active search filter.
                SnippetsListBox.SelectedItem = match;
            }
        }
        finally
        {
            _suppressFieldEvents = false;
        }
    }

    private void LoadSelectedSnippetIntoEditor(TextSnippet? snippet)
    {
        _selectedSnippet = snippet;

        if (snippet is null)
        {
            EditorContainer.Visibility = Visibility.Collapsed;
            NoSelectionPanel.Visibility = Visibility.Visible;
            return;
        }

        NoSelectionPanel.Visibility = Visibility.Collapsed;
        EditorContainer.Visibility = Visibility.Visible;

        _suppressFieldEvents = true;
        try
        {
            TriggerTextBox.Text = snippet.Trigger;
            ContentTextBox.Text = snippet.Content;
            SnippetEnabledCheckBox.IsChecked = snippet.IsEnabled;
            ModeDelimiterRadio.IsChecked = snippet.TriggerMode == SnippetTriggerMode.OnDelimiter;
            ModeImmediateRadio.IsChecked = snippet.TriggerMode == SnippetTriggerMode.Immediate;
        }
        finally
        {
            _suppressFieldEvents = false;
        }

        CheckDuplicateTrigger();
        UpdatePreview();
    }

    private void CheckDuplicateTrigger()
    {
        if (_selectedSnippet is null)
        {
            DuplicateWarningBanner.Visibility = Visibility.Collapsed;
            return;
        }

        string trigger = _selectedSnippet.Trigger.Trim();
        bool hasDuplicate = !string.IsNullOrEmpty(trigger) && _settings.TextExpander.Snippets.Any(s =>
            s.Id != _selectedSnippet.Id &&
            string.Equals(s.Trigger.Trim(), trigger, StringComparison.OrdinalIgnoreCase));

        DuplicateWarningBanner.Visibility = hasDuplicate ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdatePreview()
    {
        if (_selectedSnippet is null)
        {
            PreviewTextBlock.Text = string.Empty;
            return;
        }

        string? clipSample = null;
        try
        {
            if (Clipboard.ContainsText())
            {
                clipSample = Clipboard.GetText();
            }
        }
        catch
        {
            clipSample = "(pano metni)";
        }

        PreviewTextBlock.Text = TextExpanderService.BuildPreviewText(
            _selectedSnippet.Content,
            _settings.PasswordGenerator,
            clipSample);
    }

    private void ShowFeedback(string message)
    {
        FeedbackText.Text = message;
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private void MasterEnabledCheckBox_Click(object sender, RoutedEventArgs e)
    {
        _settings.TextExpander.IsEnabled = MasterEnabledCheckBox.IsChecked == true;
        _settingsService.Save(_settings);
        _engine.ClearBuffer();
        _engine.SyncHookState();
        SyncMasterToggleUi();
        ShowFeedback(_settings.TextExpander.IsEnabled ? "Kısa kod genişletici aktif ✓" : "Kısa kod genişletici duraklatıldı");
    }

    private void AddSnippetButton_Click(object sender, RoutedEventArgs e)
    {
        var snippet = new TextSnippet
        {
            Trigger = ";yeni",
            Content = string.Empty,
            IsEnabled = true,
            TriggerMode = SnippetTriggerMode.OnDelimiter
        };

        _settings.TextExpander.Snippets.Insert(0, snippet);
        _settingsService.Save(_settings);
        _engine.SyncHookState();

        SearchTextBox.Text = string.Empty;
        _selectedSnippet = snippet;
        RefreshList(preserveSelection: true);

        TriggerTextBox.Focus();
        TriggerTextBox.SelectAll();
    }

    private void DeleteSnippetButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedSnippet is null)
        {
            return;
        }

        string removedTrigger = _selectedSnippet.Trigger;
        _settings.TextExpander.Snippets.Remove(_selectedSnippet);
        _settingsService.Save(_settings);
        _engine.SyncHookState();
        _selectedSnippet = null;
        RefreshList(preserveSelection: false);
        ShowFeedback($"Silindi: {removedTrigger}");
    }

    private void SnippetsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressFieldEvents)
        {
            return;
        }

        LoadSelectedSnippetIntoEditor((SnippetsListBox.SelectedItem as SnippetListItem)?.Snippet);
    }

    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchTextBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        RefreshList(preserveSelection: true);
    }

    private void SnippetField_Changed(object sender, TextChangedEventArgs e)
    {
        if (_suppressFieldEvents || _selectedSnippet is null)
        {
            return;
        }

        _selectedSnippet.Trigger = TriggerTextBox.Text;
        _selectedSnippet.Content = ContentTextBox.Text;
        _settingsService.Save(_settings);

        CheckDuplicateTrigger();
        UpdatePreview();
        RefreshList(preserveSelection: true, reloadEditor: false);
    }

    private void SnippetEnabledCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressFieldEvents || _selectedSnippet is null)
        {
            return;
        }

        _selectedSnippet.IsEnabled = SnippetEnabledCheckBox.IsChecked == true;
        _settingsService.Save(_settings);
        _engine.SyncHookState();
        RefreshList(preserveSelection: true);
    }

    private void TriggerMode_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _suppressFieldEvents || _selectedSnippet is null)
        {
            return;
        }

        _selectedSnippet.TriggerMode = ModeImmediateRadio.IsChecked == true
            ? SnippetTriggerMode.Immediate
            : SnippetTriggerMode.OnDelimiter;
        _settingsService.Save(_settings);
    }

    private void InsertVariable_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedSnippet is null || sender is not Button btn || btn.Tag is not string token)
        {
            return;
        }

        int caret = ContentTextBox.CaretIndex;
        string current = ContentTextBox.Text;
        ContentTextBox.Text = current.Insert(caret, token);
        ContentTextBox.CaretIndex = caret + token.Length;
        ContentTextBox.Focus();
    }

    private void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Kısa Kodları Dışa Aktar",
            FileName = "shortcut-kisakodlar.json",
            Filter = "JSON Dosyası (*.json)|*.json"
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                string json = JsonSerializer.Serialize(_settings.TextExpander.Snippets, ExportJsonOptions);
                File.WriteAllText(dialog.FileName, json);
                ShowFeedback($"Dışa aktarıldı ({_settings.TextExpander.Snippets.Count} kayıt) ✓");
            }
            catch (Exception ex)
            {
                ShowFeedback($"Dışa aktarma hatası: {ex.Message}");
            }
        }
    }

    private void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Kısa Kodları İçe Aktar",
            Filter = "JSON Dosyası (*.json)|*.json"
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                string json = SafeFileLoader.ReadTextSafe(dialog.FileName);
                List<TextSnippet>? imported = JsonSerializer.Deserialize<List<TextSnippet>>(json, ExportJsonOptions);
                if (imported is null || imported.Count == 0)
                {
                    ShowFeedback("Dosyada geçerli kısa kod bulunamadı.");
                    return;
                }

                int added = 0;
                foreach (TextSnippet? item in imported)
                {
                    if (item is null || string.IsNullOrWhiteSpace(item.Trigger))
                    {
                        continue;
                    }

                    item.Id = Guid.NewGuid().ToString("N");
                    item.Trigger = item.Trigger.Trim();
                    item.Content ??= string.Empty;
                    _settings.TextExpander.Snippets.Add(item);
                    added++;
                }

                _settingsService.Save(_settings);
                _engine.SyncHookState();
                RefreshList(preserveSelection: false);
                ShowFeedback($"{added} kısa kod içe aktarıldı ✓");
            }
            catch (Exception ex)
            {
                ShowFeedback($"İçe aktarma hatası: {ex.Message}");
            }
        }
    }

    // Suppress automatic expansion while editing triggers/templates, but allow live testing inside TestSandboxTextBox!
    private void EditorBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _engine.IsSuppressedByEditor = true;
        _engine.ClearBuffer();
    }

    private void EditorBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _engine.IsSuppressedByEditor = false;
    }

    private void ExcludedAppsTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ExcludedAppsPlaceholder.Visibility = string.IsNullOrEmpty(ExcludedAppsTextBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (_suppressFieldEvents)
        {
            return;
        }

        _settings.TextExpander.ExcludedProcesses = TextExpanderSettings.ParseExcludedProcesses(ExcludedAppsTextBox.Text);
        _engine.InvalidateForegroundCache();
        _settingsService.Save(_settings);
    }

    private void ExcludedAppsTextBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _engine.IsSuppressedByEditor = false;
    }

    private void TestSandbox_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _engine.IsSuppressedByEditor = false;
        _engine.ClearBuffer();
    }
}
