using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace Shortcut.Tools.ColorPicker;

public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public Color ToWpfColor() => Color.FromRgb(R, G, B);
}

public static partial class ColorPickerService
{
    public static string ToHex(RgbColor c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static string ToRgbString(RgbColor c) => $"rgb({c.R}, {c.G}, {c.B})";

    public static string ToHslString(RgbColor c)
    {
        (int h, int s, int l) = ToHsl(c);
        return $"hsl({h}, {s}%, {l}%)";
    }

    public static string ToWpfColorString(RgbColor c) => $"Color.FromRgb({c.R}, {c.G}, {c.B})";

    public static (int H, int S, int L) ToHsl(RgbColor c)
    {
        double r = c.R / 255.0;
        double g = c.G / 255.0;
        double b = c.B / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;

        double h = 0;
        double l = (max + min) / 2.0;
        double s = 0;

        if (delta > 0.00001)
        {
            s = l > 0.5
                ? delta / (2.0 - max - min)
                : delta / (max + min);

            if (Math.Abs(max - r) < 0.00001)
            {
                h = ((g - b) / delta) + (g < b ? 6.0 : 0.0);
            }
            else if (Math.Abs(max - g) < 0.00001)
            {
                h = ((b - r) / delta) + 2.0;
            }
            else
            {
                h = ((r - g) / delta) + 4.0;
            }

            h *= 60.0;
        }

        return (
            (int)Math.Round(h) % 360,
            (int)Math.Round(s * 100),
            (int)Math.Round(l * 100));
    }

    public static bool TryParseColor(string? input, out RgbColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string trimmed = input.Trim();

        // Match #RGB or #RRGGBB (with or without leading '#')
        string hex = trimmed.StartsWith('#') ? trimmed[1..] : trimmed;
        if (hex.Length == 3 &&
            char.IsAsciiHexDigit(hex[0]) &&
            char.IsAsciiHexDigit(hex[1]) &&
            char.IsAsciiHexDigit(hex[2]))
        {
            byte r = Convert.ToByte(new string(hex[0], 2), 16);
            byte g = Convert.ToByte(new string(hex[1], 2), 16);
            byte b = Convert.ToByte(new string(hex[2], 2), 16);
            color = new RgbColor(r, g, b);
            return true;
        }

        if (hex.Length == 6 &&
            hex.All(char.IsAsciiHexDigit) &&
            byte.TryParse(hex[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte rr) &&
            byte.TryParse(hex[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte gg) &&
            byte.TryParse(hex[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte bb))
        {
            color = new RgbColor(rr, gg, bb);
            return true;
        }

        // Match rgb(r, g, b)
        Match rgbMatch = RgbRegex().Match(trimmed);
        if (rgbMatch.Success &&
            byte.TryParse(rgbMatch.Groups[1].Value, out byte rVal) &&
            byte.TryParse(rgbMatch.Groups[2].Value, out byte gVal) &&
            byte.TryParse(rgbMatch.Groups[3].Value, out byte bVal))
        {
            color = new RgbColor(rVal, gVal, bVal);
            return true;
        }

        return false;
    }

    public static bool IsLightColor(RgbColor c) => GetRelativeLuminance(c) > 0.42;

    public static double GetContrastRatio(RgbColor a, RgbColor b)
    {
        double l1 = GetRelativeLuminance(a);
        double l2 = GetRelativeLuminance(b);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    public static RgbColor FromHsl(double h, double sPercent, double lPercent)
    {
        h = ((h % 360.0) + 360.0) % 360.0;
        double s = Math.Clamp(sPercent, 0, 100) / 100.0;
        double l = Math.Clamp(lPercent, 0, 100) / 100.0;

        double c = (1.0 - Math.Abs((2.0 * l) - 1.0)) * s;
        double x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
        double m = l - (c / 2.0);

        (double r1, double g1, double b1) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };

        return new RgbColor(
            (byte)Math.Clamp(Math.Round((r1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((g1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((b1 + m) * 255.0), 0, 255));
    }

    public static IReadOnlyList<(string Label, RgbColor Color)> GenerateShades(RgbColor baseColor)
    {
        (int h, int s, _) = ToHsl(baseColor);
        (string label, double l)[] steps =
        [
            ("50", 95), ("100", 88), ("200", 78), ("300", 67), ("400", 56),
            ("500", 47), ("600", 38), ("700", 30), ("800", 22), ("900", 14)
        ];

        var result = new List<(string, RgbColor)>(steps.Length);
        foreach ((string label, double l) in steps)
        {
            result.Add((label, FromHsl(h, s, l)));
        }

        return result;
    }

    public static IReadOnlyList<(string Label, RgbColor Color)> GenerateHarmonies(RgbColor baseColor)
    {
        (int h, int s, int l) = ToHsl(baseColor);
        return
        [
            ("Tamamlayıcı", FromHsl(h + 180, s, l)),
            ("Analog −", FromHsl(h - 30, s, l)),
            ("Analog +", FromHsl(h + 30, s, l)),
            ("Üçlü", FromHsl(h + 120, s, l))
        ];
    }

    private static double GetRelativeLuminance(RgbColor c)
    {
        static double Linearize(byte channel)
        {
            double s = channel / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Linearize(c.R)) + (0.7152 * Linearize(c.G)) + (0.0722 * Linearize(c.B));
    }

    [GeneratedRegex(@"^rgb\s*\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*\)$", RegexOptions.IgnoreCase)]
    private static partial Regex RgbRegex();
}

