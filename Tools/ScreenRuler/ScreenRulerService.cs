namespace Shortcut.Tools.ScreenRuler;

public readonly record struct RulerMeasurement(
    int StartX,
    int StartY,
    int EndX,
    int EndY)
{
    public int Left => Math.Min(StartX, EndX);
    public int Top => Math.Min(StartY, EndY);
    public int Right => Math.Max(StartX, EndX);
    public int Bottom => Math.Max(StartY, EndY);

    public int Width => Math.Abs(EndX - StartX);
    public int Height => Math.Abs(EndY - StartY);

    public double Diagonal => Math.Sqrt((Width * (double)Width) + (Height * (double)Height));

    public string FormatCompact() => $"{Width}x{Height}";

    public string FormatCss() => $"width: {Width}px; height: {Height}px;";

    public string FormatAspectRatio()
    {
        if (Width <= 0 || Height <= 0)
        {
            return string.Empty;
        }

        int gcd = GreatestCommonDivisor(Width, Height);
        int rw = Width / gcd;
        int rh = Height / gcd;
        if (rw <= 32 && rh <= 32)
        {
            return $"{rw}:{rh}";
        }

        return Width >= Height
            ? $"{Width / (double)Height:0.##}:1"
            : $"1:{Height / (double)Width:0.##}";
    }

    private static int GreatestCommonDivisor(int a, int b)
    {
        while (b != 0)
        {
            int t = a % b;
            a = b;
            b = t;
        }

        return Math.Max(1, a);
    }
}

public readonly record struct SmartEdgeBounds(
    int LeftX,
    int RightX,
    int TopY,
    int BottomY)
{
    public int Width => Math.Max(0, RightX - LeftX);
    public int Height => Math.Max(0, BottomY - TopY);
}

public static class ScreenRulerService
{
    /// <summary>
    /// Scans outward from (originX, originY) in a raw BGRA32 pixel buffer to find color edges.
    /// </summary>
    public static SmartEdgeBounds DetectSmartEdges(
        byte[] bgraPixels,
        int imageWidth,
        int imageHeight,
        int originX,
        int originY,
        int colorDeltaThreshold = 42)
    {
        if (imageWidth <= 0 || imageHeight <= 0 || bgraPixels.Length < imageWidth * imageHeight * 4)
        {
            return new SmartEdgeBounds(originX, originX, originY, originY);
        }

        int x0 = Math.Clamp(originX, 0, imageWidth - 1);
        int y0 = Math.Clamp(originY, 0, imageHeight - 1);

        int baseOffset = ((y0 * imageWidth) + x0) * 4;
        byte baseB = bgraPixels[baseOffset];
        byte baseG = bgraPixels[baseOffset + 1];
        byte baseR = bgraPixels[baseOffset + 2];

        int leftX = x0;
        for (int x = x0 - 1; x >= 0; x--)
        {
            if (ExceedsThreshold(bgraPixels, imageWidth, x, y0, baseR, baseG, baseB, colorDeltaThreshold))
            {
                break;
            }

            leftX = x;
        }

        int rightX = x0;
        for (int x = x0 + 1; x < imageWidth; x++)
        {
            if (ExceedsThreshold(bgraPixels, imageWidth, x, y0, baseR, baseG, baseB, colorDeltaThreshold))
            {
                break;
            }

            rightX = x;
        }

        int topY = y0;
        for (int y = y0 - 1; y >= 0; y--)
        {
            if (ExceedsThreshold(bgraPixels, imageWidth, x0, y, baseR, baseG, baseB, colorDeltaThreshold))
            {
                break;
            }

            topY = y;
        }

        int bottomY = y0;
        for (int y = y0 + 1; y < imageHeight; y++)
        {
            if (ExceedsThreshold(bgraPixels, imageWidth, x0, y, baseR, baseG, baseB, colorDeltaThreshold))
            {
                break;
            }

            bottomY = y;
        }

        return new SmartEdgeBounds(leftX, rightX + 1, topY, bottomY + 1);
    }

    private static bool ExceedsThreshold(
        byte[] pixels,
        int width,
        int x,
        int y,
        byte baseR,
        byte baseG,
        byte baseB,
        int threshold)
    {
        int offset = ((y * width) + x) * 4;
        int delta = Math.Abs(pixels[offset] - baseB)
                  + Math.Abs(pixels[offset + 1] - baseG)
                  + Math.Abs(pixels[offset + 2] - baseR);
        return delta > threshold;
    }
}

