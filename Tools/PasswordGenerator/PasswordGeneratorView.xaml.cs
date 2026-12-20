using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Shortcut.Core;

namespace Shortcut.Tools.PasswordGenerator;

public partial class PasswordGeneratorView : UserControl
{
    private static readonly SolidColorBrush WeakBrush = CreateFrozenBrush(239, 68, 68);
    private static readonly SolidColorBrush MediumBrush = CreateFrozenBrush(245, 158, 11);
    private static readonly SolidColorBrush StrongBrush = CreateFrozenBrush(34, 197, 94);
    private static readonly SolidColorBrush VeryStrongBrush = CreateFrozenBrush(16, 185, 129);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private readonly IToolHost _host;
    private readonly AppSettings _settings;
    private readonly SettingsService _settingsService;
    private readonly DispatcherTimer _saveDebounceTimer;
    private bool _isInitializing;
    private string _currentPassword = string.Empty;

    public PasswordGeneratorView(IToolHost host, AppSettings settings, SettingsService settingsService)
    {
        _host = host;
        _settings = settings;
        _settingsService = settingsService;

        InitializeComponent();

        _saveDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _saveDebounceTimer.Tick += (_, _) =>
        {
            _saveDebounceTimer.Stop();
            _settingsService.Save(_settings);
        };

        SizeChanged += (_, _) => UpdateStrengthIndicator(_settings.PasswordGenerator);

        LoadOptionsIntoUi();
        Regenerate();
    }

    public void OnShown()
    {
        Regenerate();
        Dispatcher.BeginInvoke(() => Focus());
    }

    public bool HandleKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                _host.RequestClose();
                return true;

            case Key.Enter when e.OriginalSource is not ToggleButton and not Button:
                CopyAndClose();
                return true;

            case Key.R when Keyboard.Modifiers == ModifierKeys.None:
                Regenerate();
                return true;

            case Key.Space when Keyboard.Modifiers == ModifierKeys.None && e.OriginalSource is not ToggleButton and not Button:
                Regenerate();
                return true;

            default:
                return false;
        }
    }

    private void LoadOptionsIntoUi()
    {
        _isInitializing = true;
        try
        {
            PasswordOptions options = _settings.PasswordGenerator;
            options.Normalize();

            RandomModeRadio.IsChecked = !options.UsePassphrase;
            PassphraseModeRadio.IsChecked = options.UsePassphrase;
            SyncModePanels(options.UsePassphrase);

            LengthSlider.Value = options.Length;
            LengthValueText.Text = options.Length.ToString();
            UppercaseToggle.IsChecked = options.IncludeUppercase;
            LowercaseToggle.IsChecked = options.IncludeLowercase;
            DigitsToggle.IsChecked = options.IncludeDigits;
            SymbolsToggle.IsChecked = options.IncludeSymbols;
            ExcludeAmbiguousToggle.IsChecked = options.ExcludeAmbiguous;

            WordCountSlider.Value = options.WordCount;
            WordCountValueText.Text = options.WordCount.ToString();
            PassphraseNumberToggle.IsChecked = options.PassphraseIncludeNumber;
            PassphraseCapitalizeToggle.IsChecked = options.PassphraseCapitalize;
            SeparatorCycleButton.Content = $"Ayraç: {options.PassphraseSeparator}";
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private void SyncModePanels(bool usePassphrase)
    {
        if (RandomOptionsPanel is null || PassphraseOptionsPanel is null)
        {
            return;
        }

        RandomOptionsPanel.Visibility = usePassphrase ? Visibility.Collapsed : Visibility.Visible;
        PassphraseOptionsPanel.Visibility = usePassphrase ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Regenerate()
    {
        PasswordOptions options = _settings.PasswordGenerator;
        _currentPassword = PasswordGeneratorService.Generate(options);
        PasswordTextBox.Text = _currentPassword;
        UpdateStrengthIndicator(options);
    }

    private void UpdateStrengthIndicator(PasswordOptions options)
    {
        PasswordStrengthResult strength = PasswordGeneratorService.EvaluateStrength(options);

        StrengthFillBar.Background = strength.Level switch
        {
            PasswordStrengthLevel.Weak => WeakBrush,
            PasswordStrengthLevel.Medium => MediumBrush,
            PasswordStrengthLevel.Strong => StrongBrush,
            _ => VeryStrongBrush
        };

        double trackWidth = StrengthFillBar.Parent is FrameworkElement track && track.ActualWidth > 0
            ? track.ActualWidth
            : 120;
        StrengthFillBar.Width = Math.Round(trackWidth * strength.FillRatio);
        StrengthLabelText.Text = $"{strength.Label}  •  ~{Math.Round(strength.EntropyBits):0} bit";
    }

    private void CopyAndClose()
    {
        if (string.IsNullOrEmpty(_currentPassword))
        {
            return;
        }

        _host.CopyTextAndClose(_currentPassword);
    }

    private void RegenerateButton_Click(object sender, RoutedEventArgs e)
    {
        Regenerate();
    }

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        CopyAndClose();
    }

    private void LengthSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing || LengthValueText is null)
        {
            return;
        }

        int newLength = (int)Math.Round(e.NewValue);
        _settings.PasswordGenerator.Length = newLength;
        LengthValueText.Text = newLength.ToString();
        _saveDebounceTimer.Stop();
        _saveDebounceTimer.Start();
        Regenerate();
    }

    private void OptionToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        bool upper = UppercaseToggle.IsChecked == true;
        bool lower = LowercaseToggle.IsChecked == true;
        bool digits = DigitsToggle.IsChecked == true;
        bool symbols = SymbolsToggle.IsChecked == true;

        // Prevent turning off the last remaining character set.
        if (!upper && !lower && !digits && !symbols && sender is ToggleButton clickedToggle)
        {
            clickedToggle.IsChecked = true;
            return;
        }

        PasswordOptions options = _settings.PasswordGenerator;
        options.IncludeUppercase = upper;
        options.IncludeLowercase = lower;
        options.IncludeDigits = digits;
        options.IncludeSymbols = symbols;
        options.ExcludeAmbiguous = ExcludeAmbiguousToggle.IsChecked == true;

        _settingsService.Save(_settings);
        Regenerate();
    }

    private void ModeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _isInitializing || PassphraseModeRadio is null)
        {
            return;
        }

        bool usePassphrase = PassphraseModeRadio.IsChecked == true;
        _settings.PasswordGenerator.UsePassphrase = usePassphrase;
        SyncModePanels(usePassphrase);
        _settingsService.Save(_settings);
        Regenerate();
    }

    private void WordCountSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded || _isInitializing || WordCountValueText is null)
        {
            return;
        }

        int count = (int)Math.Round(e.NewValue);
        _settings.PasswordGenerator.WordCount = count;
        WordCountValueText.Text = count.ToString();
        _saveDebounceTimer.Stop();
        _saveDebounceTimer.Start();
        Regenerate();
    }

    private void PassphraseOption_Click(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        _settings.PasswordGenerator.PassphraseIncludeNumber = PassphraseNumberToggle.IsChecked == true;
        _settings.PasswordGenerator.PassphraseCapitalize = PassphraseCapitalizeToggle.IsChecked == true;
        _settingsService.Save(_settings);
        Regenerate();
    }

    private void SeparatorCycleButton_Click(object sender, RoutedEventArgs e)
    {
        string next = _settings.PasswordGenerator.PassphraseSeparator switch
        {
            "-" => ".",
            "." => "_",
            _ => "-"
        };

        _settings.PasswordGenerator.PassphraseSeparator = next;
        SeparatorCycleButton.Content = $"Ayraç: {next}";
        _settingsService.Save(_settings);
        Regenerate();
    }
}
