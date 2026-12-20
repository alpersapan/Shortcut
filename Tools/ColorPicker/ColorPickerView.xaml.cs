using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Shortcut.Core;

namespace Shortcut.Tools.ColorPicker;

public partial class ColorPickerView : UserControl
{
    private const int MaxRecentColors = 12;

    private static readonly RgbColor WhiteColor = new(255, 255, 255);
    private static readonly RgbColor BlackColor = new(0, 0, 0);

    private readonly IToolHost _host;
    private readonly AppSettings _settings;
    private readonly SettingsService _settingsService;
    private readonly DispatcherTimer _feedbackTimer;

    private RgbColor _currentColor = new(79, 140, 255);
    private RgbColor _contrastFg = new(248, 250, 252);
    private RgbColor _contrastBg = new(21, 24, 32);
    private bool _suppressUiEvents;
    private bool _isPickingFromScreen;

    public ColorPickerView(IToolHost host, AppSettings settings, SettingsService settingsService)
    {
        _host = host;
        _settings = settings;
        _settingsService = settingsService;

        InitializeComponent();

        _feedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _feedbackTimer.Tick += (_, _) =>
        {
            _feedbackTimer.Stop();
            FeedbackText.Text = string.Empty;
        };

        if (_settings.RecentColors.Count > 0 &&
            ColorPickerService.TryParseColor(_settings.RecentColors[0], out RgbColor lastColor))
        {
            _currentColor = lastColor;
        }

        ApplyColorToUi(_currentColor, updateInputText: true);
        RebuildRecentSwatches();
        UpdateContrastPairUi();
    }

    public void OnShown()
    {
        Dispatcher.BeginInvoke(() => Focus());
    }

    public bool HandleKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _host.RequestClose();
            return true;
        }

        if (e.Key == Key.P &&
            Keyboard.Modifiers == ModifierKeys.None &&
            e.OriginalSource is not TextBox)
        {
            _ = PickFromScreenAsync();
            return true;
        }

        if (e.Key == Key.Enter && e.OriginalSource is not Button)
        {
            CopyFormat(ColorPickerService.ToHex(_currentColor), "HEX");
            return true;
        }

        return false;
    }

    private async Task PickFromScreenAsync()
    {
        if (_isPickingFromScreen)
        {
            return;
        }

        _isPickingFromScreen = true;
        Window? ownerWindow = Window.GetWindow(this);

        try
        {
            ownerWindow?.Hide();

            // Wait briefly so Windows removes the Color Picker window from the screen before capturing.
            await Task.Delay(110);

            var overlay = new ScreenEyedropperWindow();
            bool? result = overlay.ShowDialog();

            if (result == true && overlay.PickedColor.HasValue)
            {
                _currentColor = overlay.PickedColor.Value;
                ApplyColorToUi(_currentColor, updateInputText: true);
                AddRecentColor(_currentColor);
                ShowFeedback($"Seçildi: {ColorPickerService.ToHex(_currentColor)}");
            }
        }
        catch (Exception ex)
        {
            ShowFeedback($"Ekran yakalanamadı: {ex.Message}");
        }
        finally
        {
            if (ownerWindow is not null &&
                !Dispatcher.HasShutdownStarted &&
                PresentationSource.FromVisual(ownerWindow) is not null)
            {
                try
                {
                    ownerWindow.Show();
                    ownerWindow.Activate();
                }
                catch (InvalidOperationException)
                {
                    // Owner window was closed during shutdown.
                }
            }

            _isPickingFromScreen = false;
            Focus();
        }
    }

    private void ApplyColorToUi(RgbColor color, bool updateInputText)
    {
        _suppressUiEvents = true;
        try
        {
            string hex = ColorPickerService.ToHex(color);
            string rgb = ColorPickerService.ToRgbString(color);
            string hsl = ColorPickerService.ToHslString(color);
            string wpf = ColorPickerService.ToWpfColorString(color);

            PreviewSwatchBorder.Background = new SolidColorBrush(color.ToWpfColor());
            SwatchOverlayText.Text = hex;
            SwatchOverlayText.Foreground = ColorPickerService.IsLightColor(color)
                ? Brushes.Black
                : Brushes.White;

            if (updateInputText)
            {
                ColorInputTextBox.Text = hex;
            }

            RedSlider.Value = color.R;
            GreenSlider.Value = color.G;
            BlueSlider.Value = color.B;
            RedValueText.Text = color.R.ToString();
            GreenValueText.Text = color.G.ToString();
            BlueValueText.Text = color.B.ToString();

            HexFormatText.Text = hex;
            RgbFormatText.Text = rgb;
            HslFormatText.Text = hsl;
            WpfFormatText.Text = wpf;

            double whiteContrast = ColorPickerService.GetContrastRatio(color, WhiteColor);
            double blackContrast = ColorPickerService.GetContrastRatio(color, BlackColor);
            ContrastInfoText.Text = $"Kontrast — Beyaz: {whiteContrast:0.0}:1 • Siyah: {blackContrast:0.0}:1";

            RebuildShadesAndHarmonies(color);
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void RebuildShadesAndHarmonies(RgbColor color)
    {
        ShadesStripPanel.Children.Clear();
        foreach ((string label, RgbColor shade) in ColorPickerService.GenerateShades(color))
        {
            RgbColor captured = shade;
            string hex = ColorPickerService.ToHex(shade);
            var tile = new Border
            {
                Background = new SolidColorBrush(shade.ToWpfColor()),
                BorderBrush = new SolidColorBrush(Color.FromRgb(45, 52, 70)),
                BorderThickness = new Thickness(0.5),
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(1.5, 0, 1.5, 0),
                Cursor = Cursors.Hand,
                ToolTip = $"{label}  •  {hex}\nSol Tık: Kopyala  •  Sağ Tık: Rengi Yükle"
            };
            tile.MouseLeftButtonDown += (_, _) =>
            {
                if (_host.CopyText(hex))
                {
                    ShowFeedback($"Ton {label} kopyalandı: {hex}");
                }
            };
            tile.MouseRightButtonDown += (_, _) =>
            {
                _currentColor = captured;
                ApplyColorToUi(_currentColor, updateInputText: true);
            };
            ShadesStripPanel.Children.Add(tile);
        }

        HarmoniesPanel.Children.Clear();
        foreach ((string name, RgbColor harmony) in ColorPickerService.GenerateHarmonies(color))
        {
            RgbColor captured = harmony;
            string hex = ColorPickerService.ToHex(harmony);
            var chip = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(21, 24, 32)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(50, 56, 74)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(2, 0, 2, 0),
                Cursor = Cursors.Hand,
                ToolTip = $"{name}: {hex}\nSol Tık: Kopyala  •  Sağ Tık: Rengi Yükle"
            };

            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new Border
            {
                Width = 14,
                Height = 14,
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(harmony.ToWpfColor()),
                Margin = new Thickness(0, 0, 6, 0)
            });
            sp.Children.Add(new TextBlock
            {
                Text = name,
                Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            chip.Child = sp;

            chip.MouseLeftButtonDown += (_, _) =>
            {
                if (_host.CopyText(hex))
                {
                    ShowFeedback($"{name} kopyalandı: {hex}");
                }
            };
            chip.MouseRightButtonDown += (_, _) =>
            {
                _currentColor = captured;
                ApplyColorToUi(_currentColor, updateInputText: true);
            };
            HarmoniesPanel.Children.Add(chip);
        }
    }

    private void UpdateContrastPairUi()
    {
        double ratio = ColorPickerService.GetContrastRatio(_contrastFg, _contrastBg);
        bool passAa = ratio >= 4.5;
        bool passAaa = ratio >= 7.0;

        ContrastPreviewBox.Background = new SolidColorBrush(_contrastBg.ToWpfColor());
        ContrastPreviewText.Foreground = new SolidColorBrush(_contrastFg.ToWpfColor());
        ContrastPreviewText.Text = $"Örnek Metin Aa  •  {ColorPickerService.ToHex(_contrastFg)} / {ColorPickerService.ToHex(_contrastBg)}";
        ContrastPairRatioText.Text = $"{ratio:0.0}:1";

        WcagAaBadge.Background = new SolidColorBrush(passAa ? Color.FromRgb(20, 83, 45) : Color.FromRgb(127, 29, 29));
        WcagAaText.Foreground = new SolidColorBrush(passAa ? Color.FromRgb(134, 239, 172) : Color.FromRgb(252, 165, 165));
        WcagAaText.Text = passAa ? "AA ✓" : "AA ✕";

        WcagAaaBadge.Background = new SolidColorBrush(passAaa ? Color.FromRgb(20, 83, 45) : Color.FromRgb(63, 63, 70));
        WcagAaaText.Foreground = new SolidColorBrush(passAaa ? Color.FromRgb(134, 239, 172) : Color.FromRgb(161, 161, 170));
        WcagAaaText.Text = passAaa ? "AAA ✓" : "AAA ✕";
    }

    private void AssignContrastFg_Click(object sender, RoutedEventArgs e)
    {
        _contrastFg = _currentColor;
        UpdateContrastPairUi();
    }

    private void AssignContrastBg_Click(object sender, RoutedEventArgs e)
    {
        _contrastBg = _currentColor;
        UpdateContrastPairUi();
    }

    private void SwapContrastColors_Click(object sender, RoutedEventArgs e)
    {
        (_contrastFg, _contrastBg) = (_contrastBg, _contrastFg);
        UpdateContrastPairUi();
    }

    private void AddRecentColor(RgbColor color)
    {
        string hex = ColorPickerService.ToHex(color);
        _settings.RecentColors.RemoveAll(c => string.Equals(c, hex, StringComparison.OrdinalIgnoreCase));
        _settings.RecentColors.Insert(0, hex);

        if (_settings.RecentColors.Count > MaxRecentColors)
        {
            _settings.RecentColors.RemoveRange(MaxRecentColors, _settings.RecentColors.Count - MaxRecentColors);
        }

        _settingsService.Save(_settings);
        RebuildRecentSwatches();
    }

    private void RebuildRecentSwatches()
    {
        RecentColorsPanel.Children.Clear();

        if (_settings.RecentColors.Count == 0)
        {
            RecentColorsPanel.Children.Add(new TextBlock
            {
                Text = "Henüz ekrandan seçilmiş renk yok.",
                Foreground = new SolidColorBrush(Color.FromRgb(92, 99, 117)),
                FontSize = 11.5
            });
            return;
        }

        foreach (string hex in _settings.RecentColors)
        {
            if (!ColorPickerService.TryParseColor(hex, out RgbColor swatchColor))
            {
                continue;
            }

            RgbColor captured = swatchColor;
            var swatchButton = new Button
            {
                Width = 28,
                Height = 28,
                Margin = new Thickness(0, 0, 7, 7),
                ToolTip = hex,
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(captured.ToWpfColor()),
                BorderBrush = new SolidColorBrush(Color.FromRgb(75, 85, 110)),
                BorderThickness = new Thickness(1)
            };

            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });
            borderFactory.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush")
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent)
            });
            borderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            template.VisualTree = borderFactory;
            swatchButton.Template = template;

            swatchButton.Click += (_, _) =>
            {
                _currentColor = captured;
                ApplyColorToUi(_currentColor, updateInputText: true);
            };

            RecentColorsPanel.Children.Add(swatchButton);
        }
    }

    private void CopyFormat(string value, string label)
    {
        if (_host.CopyText(value))
        {
            AddRecentColor(_currentColor);
            ShowFeedback($"{label} kopyalandı: {value}");
        }
    }

    private void ShowFeedback(string message)
    {
        FeedbackText.Text = message;
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private async void PickFromScreenButton_Click(object sender, RoutedEventArgs e)
    {
        await PickFromScreenAsync();
    }

    private void ColorInputTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents)
        {
            return;
        }

        if (ColorPickerService.TryParseColor(ColorInputTextBox.Text, out RgbColor parsed))
        {
            _currentColor = parsed;
            ApplyColorToUi(_currentColor, updateInputText: false);
        }
    }

    private void RgbSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || RedSlider is null || GreenSlider is null || BlueSlider is null)
        {
            return;
        }

        _currentColor = new RgbColor(
            (byte)Math.Round(RedSlider.Value),
            (byte)Math.Round(GreenSlider.Value),
            (byte)Math.Round(BlueSlider.Value));

        ApplyColorToUi(_currentColor, updateInputText: true);
    }

    private void CopyHex_Click(object sender, RoutedEventArgs e) =>
        CopyFormat(ColorPickerService.ToHex(_currentColor), "HEX");

    private void CopyRgb_Click(object sender, RoutedEventArgs e) =>
        CopyFormat(ColorPickerService.ToRgbString(_currentColor), "RGB");

    private void CopyHsl_Click(object sender, RoutedEventArgs e) =>
        CopyFormat(ColorPickerService.ToHslString(_currentColor), "HSL");

    private void CopyWpf_Click(object sender, RoutedEventArgs e) =>
        CopyFormat(ColorPickerService.ToWpfColorString(_currentColor), "C#");
}

