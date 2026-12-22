using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Shortcut.Core;

namespace Shortcut.UI;

public partial class ChordHintWindow : Window
{
    private static readonly SolidColorBrush KeyBadgeBg = CreateFrozenBrush(42, 46, 59);
    private static readonly SolidColorBrush KeyBadgeBorder = CreateFrozenBrush(79, 140, 255);
    private static readonly SolidColorBrush KeyTextBrush = CreateFrozenBrush(235, 242, 255);
    private static readonly SolidColorBrush LabelTextBrush = CreateFrozenBrush(209, 213, 219);

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private bool _allowRealClose;

    public ChordHintWindow()
    {
        InitializeComponent();
    }

    public void UpdateChordState(ChordStateChangedEventArgs state)
    {
        if (!state.IsActive)
        {
            Hide();
            return;
        }

        PrefixText.Text = state.PrefixDisplay;
        OptionsPanel.Children.Clear();

        foreach (ChordOption option in state.Options)
        {
            var itemPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 2, 12, 2)
            };

            var keyBadge = new Border
            {
                Background = KeyBadgeBg,
                BorderBrush = KeyBadgeBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(0, 0, 6, 0),
                Child = new TextBlock
                {
                    Text = option.Key.ToString(),
                    Foreground = KeyTextBrush,
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold
                }
            };

            var labelText = new TextBlock
            {
                Text = option.Label,
                Foreground = LabelTextBrush,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };

            itemPanel.Children.Add(keyBadge);
            itemPanel.Children.Add(labelText);
            OptionsPanel.Children.Add(itemPanel);
        }

        Rect workArea = SystemParameters.WorkArea;
        MaxWidth = Math.Max(420, workArea.Width - 24);

        if (!IsVisible)
        {
            Show();
        }

        UpdateLayout();
        PositionBottomRight();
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
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    private void PositionBottomRight()
    {
        Rect workArea = SystemParameters.WorkArea;
        Left = Math.Max(workArea.Left, workArea.Right - ActualWidth);
        Top = Math.Max(workArea.Top, workArea.Bottom - ActualHeight);
    }
}

