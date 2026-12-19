using Drawing = System.Drawing;

namespace Shortcut.Tools.ScreenCapture;

public enum AnnotationToolKind
{
    Pixelate,
    Arrow,
    Rectangle,
    Highlighter,
    StepBadge,
    Text
}

public enum BeautifyTheme
{
    Midnight,
    Ocean,
    Sunset,
    Emerald,
    CleanLight
}

public sealed record BeautifyOptions(
    bool Enabled = false,
    BeautifyTheme Theme = BeautifyTheme.Midnight,
    int Padding = 40,
    int CornerRadius = 14);

public sealed record CaptureAnnotation(
    AnnotationToolKind Kind,
    Drawing.PointF Start,
    Drawing.PointF End,
    Drawing.Color Color,
    float StrokeWidth = 4f,
    int StepNumber = 1,
    string? Text = null);

