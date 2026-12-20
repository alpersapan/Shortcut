using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using DrawingImaging = System.Drawing.Imaging;

namespace Shortcut.Tools.ScreenCapture;

public enum CaptureExportFormat
{
    Png,
    Jpeg,
    Ico,
    Bmp
}

public sealed record CaptureExportOptions(
    CaptureExportFormat Format,
    int TargetWidth,
    int TargetHeight,
    int JpegQuality = 88);

public sealed record CapturedImageInfo(
    Drawing.Bitmap Bitmap,
    string SourceName,
    string OriginalFormatLabel,
    long OriginalBytes);

public static class ScreenCaptureService
{
    private static readonly int[] IcoFrameSizes = [16, 32, 48, 64, 256];

    public static CapturedImageInfo CreateFromBitmap(Drawing.Bitmap bitmap, string sourceName = "ekran-alintisi")
    {
        var clone = new Drawing.Bitmap(bitmap.Width, bitmap.Height, DrawingImaging.PixelFormat.Format32bppArgb);
        try
        {
            using (Drawing.Graphics g = Drawing.Graphics.FromImage(clone))
            {
                g.DrawImage(bitmap, 0, 0, bitmap.Width, bitmap.Height);
            }

            using var ms = new MemoryStream();
            clone.Save(ms, DrawingImaging.ImageFormat.Png);

            return new CapturedImageInfo(
                Bitmap: clone,
                SourceName: sourceName,
                OriginalFormatLabel: "PNG",
                OriginalBytes: ms.Length);
        }
        catch
        {
            clone.Dispose();
            throw;
        }
    }

    public static CapturedImageInfo LoadFromFile(string filePath)
    {
        byte[] fileBytes = File.ReadAllBytes(filePath);
        string ext = Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(ext))
        {
            ext = "IMG";
        }

        // Modern PNG-compressed .ico files (including our own exports) are not supported by GDI+ Image.FromStream;
        // decode them via WPF BitmapDecoder and pick the highest-resolution frame.
        if (string.Equals(ext, "ICO", StringComparison.OrdinalIgnoreCase))
        {
            return LoadViaWpfDecoder(fileBytes, Path.GetFileNameWithoutExtension(filePath), ext);
        }

        try
        {
            using var ms = new MemoryStream(fileBytes);
            using var temp = Drawing.Image.FromStream(ms);

            var clone = new Drawing.Bitmap(temp.Width, temp.Height, DrawingImaging.PixelFormat.Format32bppArgb);
            try
            {
                using (Drawing.Graphics g = Drawing.Graphics.FromImage(clone))
                {
                    g.DrawImage(temp, 0, 0, temp.Width, temp.Height);
                }

                return new CapturedImageInfo(
                    Bitmap: clone,
                    SourceName: Path.GetFileNameWithoutExtension(filePath),
                    OriginalFormatLabel: ext,
                    OriginalBytes: fileBytes.LongLength);
            }
            catch
            {
                clone.Dispose();
                throw;
            }
        }
        catch (ArgumentException)
        {
            return LoadViaWpfDecoder(fileBytes, Path.GetFileNameWithoutExtension(filePath), ext);
        }
    }

    private static CapturedImageInfo LoadViaWpfDecoder(byte[] fileBytes, string sourceName, string ext)
    {
        using var ms = new MemoryStream(fileBytes);
        BitmapDecoder decoder = BitmapDecoder.Create(
            ms,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);

        BitmapFrame bestFrame = decoder.Frames
            .OrderByDescending(f => f.PixelWidth * f.PixelHeight)
            .First();

        CapturedImageInfo info = LoadFromBitmapSource(bestFrame);
        return info with
        {
            SourceName = sourceName,
            OriginalFormatLabel = ext,
            OriginalBytes = fileBytes.LongLength
        };
    }

    public static CapturedImageInfo LoadFromBitmapSource(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));

        using var ms = new MemoryStream();
        encoder.Save(ms);
        byte[] pngBytes = ms.ToArray();

        using var readStream = new MemoryStream(pngBytes);
        using var temp = Drawing.Image.FromStream(readStream);
        var clone = new Drawing.Bitmap(temp.Width, temp.Height, DrawingImaging.PixelFormat.Format32bppArgb);
        try
        {
            using (Drawing.Graphics g = Drawing.Graphics.FromImage(clone))
            {
                g.DrawImage(temp, 0, 0, temp.Width, temp.Height);
            }

            return new CapturedImageInfo(
                Bitmap: clone,
                SourceName: "pano-gorsel",
                OriginalFormatLabel: "PNG",
                OriginalBytes: pngBytes.LongLength);
        }
        catch
        {
            clone.Dispose();
            throw;
        }
    }

    public static Drawing.Bitmap CaptureFullVirtualScreen()
    {
        Drawing.Rectangle bounds = System.Windows.Forms.SystemInformation.VirtualScreen;
        var bmp = new Drawing.Bitmap(
            Math.Max(1, bounds.Width),
            Math.Max(1, bounds.Height),
            DrawingImaging.PixelFormat.Format32bppArgb);

        try
        {
            using Drawing.Graphics g = Drawing.Graphics.FromImage(bmp);
            g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size, Drawing.CopyPixelOperation.SourceCopy);
            return bmp;
        }
        catch
        {
            bmp.Dispose();
            throw;
        }
    }

    public static Drawing.Bitmap? CropBitmap(Drawing.Bitmap source, Drawing.PointF start, Drawing.PointF end, out Drawing.Rectangle actualCrop)
    {
        Drawing.RectangleF rf = NormalizeRect(start, end);
        int x1 = Math.Clamp((int)Math.Floor(rf.Left), 0, source.Width);
        int y1 = Math.Clamp((int)Math.Floor(rf.Top), 0, source.Height);
        int x2 = Math.Clamp((int)Math.Ceiling(rf.Right), 0, source.Width);
        int y2 = Math.Clamp((int)Math.Ceiling(rf.Bottom), 0, source.Height);

        int w = x2 - x1;
        int h = y2 - y1;
        actualCrop = new Drawing.Rectangle(x1, y1, w, h);
        if (w < 8 || h < 8)
        {
            return null;
        }

        var cropped = new Drawing.Bitmap(w, h, DrawingImaging.PixelFormat.Format32bppArgb);
        try
        {
            using Drawing.Graphics g = Drawing.Graphics.FromImage(cropped);
            g.DrawImage(
                source,
                new Drawing.Rectangle(0, 0, w, h),
                new Drawing.Rectangle(x1, y1, w, h),
                Drawing.GraphicsUnit.Pixel);
            return cropped;
        }
        catch
        {
            cropped.Dispose();
            throw;
        }
    }

    public static Drawing.RectangleF GetAnnotationBounds(CaptureAnnotation item, int imgW, int imgH)
    {
        switch (item.Kind)
        {
            case AnnotationToolKind.StepBadge:
            {
                float radius = Math.Clamp(Math.Min(imgW, imgH) * 0.026f, 14f, 24f);
                return new Drawing.RectangleF(item.Start.X - radius, item.Start.Y - radius, radius * 2f, radius * 2f);
            }

            case AnnotationToolKind.Text:
            {
                string label = string.IsNullOrWhiteSpace(item.Text) ? " " : item.Text;
                float fontSize = Math.Clamp(Math.Min(imgW, imgH) * 0.028f, 15f, 26f);
                using var tmpBmp = new Drawing.Bitmap(1, 1);
                using var g = Drawing.Graphics.FromImage(tmpBmp);
                using var font = new Drawing.Font("Segoe UI", fontSize, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
                Drawing.SizeF textSize = g.MeasureString(label, font);
                const float padX = 10f;
                const float padY = 5f;
                return new Drawing.RectangleF(item.Start.X, item.Start.Y, textSize.Width + (padX * 2f), textSize.Height + (padY * 2f));
            }

            default:
                return NormalizeRect(item.Start, item.End);
        }
    }

    public static int HitTestAnnotation(IReadOnlyList<CaptureAnnotation> annotations, Drawing.PointF point, int imgW, int imgH)
    {
        for (int i = annotations.Count - 1; i >= 0; i--)
        {
            CaptureAnnotation item = annotations[i];
            switch (item.Kind)
            {
                case AnnotationToolKind.Arrow:
                {
                    float threshold = Math.Max(14f, item.StrokeWidth * 3f);
                    if (DistancePointToSegment(point, item.Start, item.End) <= threshold)
                    {
                        return i;
                    }

                    break;
                }

                case AnnotationToolKind.StepBadge:
                {
                    float radius = Math.Clamp(Math.Min(imgW, imgH) * 0.026f, 14f, 24f) + 6f;
                    float dx = point.X - item.Start.X;
                    float dy = point.Y - item.Start.Y;
                    if ((dx * dx) + (dy * dy) <= radius * radius)
                    {
                        return i;
                    }

                    break;
                }

                default:
                {
                    Drawing.RectangleF bounds = GetAnnotationBounds(item, imgW, imgH);
                    bounds.Inflate(6f, 6f);
                    if (bounds.Contains(point))
                    {
                        return i;
                    }

                    break;
                }
            }
        }

        return -1;
    }

    public static CaptureAnnotation OffsetAnnotation(CaptureAnnotation item, float dx, float dy) =>
        item with
        {
            Start = new Drawing.PointF(item.Start.X + dx, item.Start.Y + dy),
            End = new Drawing.PointF(item.End.X + dx, item.End.Y + dy)
        };

    private static float DistancePointToSegment(Drawing.PointF p, Drawing.PointF a, Drawing.PointF b)
    {
        float abx = b.X - a.X;
        float aby = b.Y - a.Y;
        float lenSq = (abx * abx) + (aby * aby);
        if (lenSq < 0.0001f)
        {
            return MathF.Sqrt(MathF.Pow(p.X - a.X, 2) + MathF.Pow(p.Y - a.Y, 2));
        }

        float t = Math.Clamp((((p.X - a.X) * abx) + ((p.Y - a.Y) * aby)) / lenSq, 0f, 1f);
        float projX = a.X + (t * abx);
        float projY = a.Y + (t * aby);
        return MathF.Sqrt(MathF.Pow(p.X - projX, 2) + MathF.Pow(p.Y - projY, 2));
    }

    public static Drawing.Bitmap RenderComposite(
        Drawing.Bitmap source,
        IReadOnlyList<CaptureAnnotation> annotations,
        BeautifyOptions beautify)
    {
        ArgumentNullException.ThrowIfNull(source);

        var annotated = new Drawing.Bitmap(source.Width, source.Height, DrawingImaging.PixelFormat.Format32bppArgb);
        using (Drawing.Graphics g = Drawing.Graphics.FromImage(annotated))
        {
            g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
            g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = Drawing2D.PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.DrawImage(source, 0, 0, source.Width, source.Height);

            foreach (CaptureAnnotation item in annotations)
            {
                DrawAnnotation(annotated, g, item);
            }
        }

        if (!beautify.Enabled)
        {
            return annotated;
        }

        using (annotated)
        {
            return ApplyBeautifyFrame(annotated, beautify);
        }
    }

    public static byte[] Export(Drawing.Bitmap composite, CaptureExportOptions options)
    {
        ArgumentNullException.ThrowIfNull(composite);

        if (options.Format == CaptureExportFormat.Ico)
        {
            return EncodeMultiResolutionIco(composite);
        }

        int width = Math.Clamp(options.TargetWidth, 1, 8192);
        int height = Math.Clamp(options.TargetHeight, 1, 8192);
        bool fillWhite = options.Format is CaptureExportFormat.Jpeg or CaptureExportFormat.Bmp;

        using Drawing.Bitmap resized = ResizeBitmap(composite, width, height, fillWhite);
        using var output = new MemoryStream();

        switch (options.Format)
        {
            case CaptureExportFormat.Png:
                resized.Save(output, DrawingImaging.ImageFormat.Png);
                break;

            case CaptureExportFormat.Jpeg:
                SaveJpeg(resized, output, Math.Clamp(options.JpegQuality, 10, 100));
                break;

            case CaptureExportFormat.Bmp:
                resized.Save(output, DrawingImaging.ImageFormat.Bmp);
                break;
        }

        return output.ToArray();
    }

    public static BitmapSource BytesToWpfBitmap(byte[] imageBytes, CaptureExportFormat format)
    {
        using var ms = new MemoryStream(imageBytes);
        if (format == CaptureExportFormat.Ico)
        {
            var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            BitmapFrame best = decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
            if (best.CanFreeze) best.Freeze();
            return best;
        }

        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = ms;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    public static BitmapSource BitmapToWpfSource(Drawing.Bitmap bitmap)
    {
        using var ms = new MemoryStream();
        bitmap.Save(ms, DrawingImaging.ImageFormat.Png);
        ms.Position = 0;

        var wpf = new BitmapImage();
        wpf.BeginInit();
        wpf.CacheOption = BitmapCacheOption.OnLoad;
        wpf.StreamSource = ms;
        wpf.EndInit();
        wpf.Freeze();
        return wpf;
    }

    public static string ToDataUri(byte[] bytes, CaptureExportFormat format) =>
        $"data:{GetMimeType(format)};base64,{System.Convert.ToBase64String(bytes)}";

    public static string GetMimeType(CaptureExportFormat format) => format switch
    {
        CaptureExportFormat.Png => "image/png",
        CaptureExportFormat.Jpeg => "image/jpeg",
        CaptureExportFormat.Ico => "image/x-icon",
        CaptureExportFormat.Bmp => "image/bmp",
        _ => "image/png"
    };

    public static string GetFileExtension(CaptureExportFormat format) => format switch
    {
        CaptureExportFormat.Png => ".png",
        CaptureExportFormat.Jpeg => ".jpg",
        CaptureExportFormat.Ico => ".ico",
        CaptureExportFormat.Bmp => ".bmp",
        _ => ".png"
    };

    public static string GetFormatLabel(CaptureExportFormat format) => format switch
    {
        CaptureExportFormat.Png => "PNG",
        CaptureExportFormat.Jpeg => "JPG",
        CaptureExportFormat.Ico => "ICO",
        CaptureExportFormat.Bmp => "BMP",
        _ => "PNG"
    };

    public static string FormatByteSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes / (1024.0 * 1024.0):0.00} MB";
    }

    private static void DrawAnnotation(Drawing.Bitmap bitmap, Drawing.Graphics g, CaptureAnnotation item)
    {
        switch (item.Kind)
        {
            case AnnotationToolKind.Pixelate:
                ApplyPixelate(bitmap, item.Start, item.End);
                break;

            case AnnotationToolKind.Rectangle:
            {
                Drawing.RectangleF rect = NormalizeRect(item.Start, item.End);
                if (rect.Width < 1 || rect.Height < 1) return;
                using var pen = new Drawing.Pen(item.Color, Math.Max(2f, item.StrokeWidth));
                pen.LineJoin = Drawing2D.LineJoin.Round;
                g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);
                break;
            }

            case AnnotationToolKind.Highlighter:
            {
                Drawing.RectangleF rect = NormalizeRect(item.Start, item.End);
                if (rect.Width < 1 || rect.Height < 1) return;
                Drawing.Color translucent = Drawing.Color.FromArgb(105, item.Color.R, item.Color.G, item.Color.B);
                using var brush = new Drawing.SolidBrush(translucent);
                g.FillRectangle(brush, rect);
                break;
            }

            case AnnotationToolKind.Arrow:
                DrawArrow(g, item.Start, item.End, item.Color, Math.Max(3f, item.StrokeWidth));
                break;

            case AnnotationToolKind.StepBadge:
                DrawStepBadge(g, item.Start, item.StepNumber, item.Color, bitmap.Width, bitmap.Height);
                break;

            case AnnotationToolKind.Text:
                if (!string.IsNullOrWhiteSpace(item.Text))
                {
                    DrawTextCallout(g, item.Start, item.Text, item.Color, bitmap.Width, bitmap.Height);
                }

                break;
        }
    }

    private static void ApplyPixelate(Drawing.Bitmap bitmap, Drawing.PointF start, Drawing.PointF end)
    {
        Drawing.RectangleF rf = NormalizeRect(start, end);
        int x1 = Math.Clamp((int)Math.Floor(rf.Left), 0, bitmap.Width);
        int y1 = Math.Clamp((int)Math.Floor(rf.Top), 0, bitmap.Height);
        int x2 = Math.Clamp((int)Math.Ceiling(rf.Right), 0, bitmap.Width);
        int y2 = Math.Clamp((int)Math.Ceiling(rf.Bottom), 0, bitmap.Height);

        int w = x2 - x1;
        int h = y2 - y1;
        if (w < 2 || h < 2)
        {
            return;
        }

        int blockSize = Math.Clamp(Math.Min(w, h) / 5, 8, 16);
        var lockRect = new Drawing.Rectangle(x1, y1, w, h);
        DrawingImaging.BitmapData data = bitmap.LockBits(
            lockRect,
            DrawingImaging.ImageLockMode.ReadWrite,
            DrawingImaging.PixelFormat.Format32bppArgb);

        try
        {
            int stride = data.Stride;
            int totalBytes = Math.Abs(stride) * h;
            byte[] buffer = new byte[totalBytes];
            Marshal.Copy(data.Scan0, buffer, 0, totalBytes);

            for (int by = 0; by < h; by += blockSize)
            {
                int bh = Math.Min(blockSize, h - by);
                for (int bx = 0; bx < w; bx += blockSize)
                {
                    int bw = Math.Min(blockSize, w - bx);
                    long sumB = 0, sumG = 0, sumR = 0;
                    int count = 0;

                    for (int py = by; py < by + bh; py++)
                    {
                        int rowOffset = py * stride;
                        for (int px = bx; px < bx + bw; px++)
                        {
                            int idx = rowOffset + (px * 4);
                            sumB += buffer[idx];
                            sumG += buffer[idx + 1];
                            sumR += buffer[idx + 2];
                            count++;
                        }
                    }

                    if (count == 0) continue;

                    byte avgB = (byte)(sumB / count);
                    byte avgG = (byte)(sumG / count);
                    byte avgR = (byte)(sumR / count);

                    for (int py = by; py < by + bh; py++)
                    {
                        int rowOffset = py * stride;
                        for (int px = bx; px < bx + bw; px++)
                        {
                            int idx = rowOffset + (px * 4);
                            buffer[idx] = avgB;
                            buffer[idx + 1] = avgG;
                            buffer[idx + 2] = avgR;
                            buffer[idx + 3] = 255;
                        }
                    }
                }
            }

            Marshal.Copy(buffer, 0, data.Scan0, totalBytes);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static void DrawArrow(Drawing.Graphics g, Drawing.PointF start, Drawing.PointF end, Drawing.Color color, float width)
    {
        float dx = end.X - start.X;
        float dy = end.Y - start.Y;
        float length = MathF.Sqrt((dx * dx) + (dy * dy));
        if (length < 4f)
        {
            return;
        }

        float ux = dx / length;
        float uy = dy / length;
        float headLength = Math.Clamp(width * 4.2f, 14f, 28f);
        float headHalfWidth = headLength * 0.48f;

        var shaftEnd = new Drawing.PointF(end.X - (ux * headLength * 0.7f), end.Y - (uy * headLength * 0.7f));
        var leftWing = new Drawing.PointF(
            end.X - (ux * headLength) - (uy * headHalfWidth),
            end.Y - (uy * headLength) + (ux * headHalfWidth));
        var rightWing = new Drawing.PointF(
            end.X - (ux * headLength) + (uy * headHalfWidth),
            end.Y - (uy * headLength) - (ux * headHalfWidth));

        using var pen = new Drawing.Pen(color, width)
        {
            StartCap = Drawing2D.LineCap.Round,
            EndCap = Drawing2D.LineCap.Flat
        };
        g.DrawLine(pen, start, shaftEnd);

        using var brush = new Drawing.SolidBrush(color);
        g.FillPolygon(brush, [end, leftWing, rightWing]);
    }

    private static void DrawStepBadge(Drawing.Graphics g, Drawing.PointF center, int stepNumber, Drawing.Color color, int imgW, int imgH)
    {
        float radius = Math.Clamp(Math.Min(imgW, imgH) * 0.026f, 14f, 24f);
        var rect = new Drawing.RectangleF(center.X - radius, center.Y - radius, radius * 2, radius * 2);

        // Subtle shadow
        var shadowRect = new Drawing.RectangleF(rect.X, rect.Y + 2f, rect.Width, rect.Height);
        using (var shadowBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(110, 0, 0, 0)))
        {
            g.FillEllipse(shadowBrush, shadowRect);
        }

        using (var fillBrush = new Drawing.SolidBrush(color))
        {
            g.FillEllipse(fillBrush, rect);
        }

        using (var borderPen = new Drawing.Pen(Drawing.Color.White, 2.2f))
        {
            g.DrawEllipse(borderPen, rect);
        }

        float fontSize = radius * 0.92f;
        using var font = new Drawing.Font("Segoe UI", fontSize, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
        using var sf = new Drawing.StringFormat
        {
            Alignment = Drawing.StringAlignment.Center,
            LineAlignment = Drawing.StringAlignment.Center
        };

        // Choose dark text for bright badge fills (e.g. yellow/white)
        double luminance = (0.299 * color.R) + (0.587 * color.G) + (0.114 * color.B);
        Drawing.Color textColor = luminance > 175 ? Drawing.Color.FromArgb(20, 24, 34) : Drawing.Color.White;
        using var textBrush = new Drawing.SolidBrush(textColor);
        g.DrawString(stepNumber.ToString(), font, textBrush, rect, sf);
    }

    private static void DrawTextCallout(Drawing.Graphics g, Drawing.PointF origin, string text, Drawing.Color color, int imgW, int imgH)
    {
        float fontSize = Math.Clamp(Math.Min(imgW, imgH) * 0.028f, 15f, 26f);
        using var font = new Drawing.Font("Segoe UI", fontSize, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
        Drawing.SizeF textSize = g.MeasureString(text, font);

        const float padX = 10f;
        const float padY = 5f;
        var pillRect = new Drawing.RectangleF(origin.X, origin.Y, textSize.Width + (padX * 2), textSize.Height + (padY * 2));

        using Drawing2D.GraphicsPath path = CreateRoundedRectPath(pillRect, 7f);
        using (var bgBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(220, 20, 24, 34)))
        {
            g.FillPath(bgBrush, path);
        }

        using (var borderPen = new Drawing.Pen(color, 1.5f))
        {
            g.DrawPath(borderPen, path);
        }

        using var textBrush = new Drawing.SolidBrush(color);
        g.DrawString(text, font, textBrush, origin.X + padX, origin.Y + padY);
    }

    private static Drawing.Bitmap ApplyBeautifyFrame(Drawing.Bitmap inner, BeautifyOptions options)
    {
        int pad = Math.Clamp(options.Padding, 16, 120);
        int radius = Math.Clamp(options.CornerRadius, 4, 32);
        int outW = inner.Width + (pad * 2);
        int outH = inner.Height + (pad * 2);

        var result = new Drawing.Bitmap(outW, outH, DrawingImaging.PixelFormat.Format32bppArgb);
        using Drawing.Graphics g = Drawing.Graphics.FromImage(result);

        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = Drawing2D.PixelOffsetMode.HighQuality;

        (Drawing.Color c1, Drawing.Color c2) = options.Theme switch
        {
            BeautifyTheme.Ocean => (Drawing.Color.FromArgb(14, 165, 233), Drawing.Color.FromArgb(37, 99, 235)),
            BeautifyTheme.Sunset => (Drawing.Color.FromArgb(168, 85, 247), Drawing.Color.FromArgb(249, 115, 22)),
            BeautifyTheme.Emerald => (Drawing.Color.FromArgb(16, 185, 129), Drawing.Color.FromArgb(15, 118, 110)),
            BeautifyTheme.CleanLight => (Drawing.Color.FromArgb(226, 232, 240), Drawing.Color.FromArgb(203, 213, 225)),
            _ => (Drawing.Color.FromArgb(30, 41, 59), Drawing.Color.FromArgb(15, 23, 42))
        };

        using (var bgBrush = new Drawing2D.LinearGradientBrush(
                   new Drawing.Rectangle(0, 0, outW, outH),
                   c1,
                   c2,
                   Drawing2D.LinearGradientMode.ForwardDiagonal))
        {
            g.FillRectangle(bgBrush, 0, 0, outW, outH);
        }

        var innerRect = new Drawing.RectangleF(pad, pad, inner.Width, inner.Height);

        // Soft multi-layer shadow
        for (int layer = 6; layer >= 1; layer--)
        {
            float spread = layer * 3f;
            int alpha = 18;
            var shadowRect = new Drawing.RectangleF(
                innerRect.X - (spread * 0.45f),
                innerRect.Y + (layer * 2.2f),
                innerRect.Width + (spread * 0.9f),
                innerRect.Height + (spread * 0.7f));
            using Drawing2D.GraphicsPath shadowPath = CreateRoundedRectPath(shadowRect, radius + (layer * 1.2f));
            using var shadowBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(alpha, 0, 0, 0));
            g.FillPath(shadowBrush, shadowPath);
        }

        // Clipped rounded screenshot
        using Drawing2D.GraphicsPath clipPath = CreateRoundedRectPath(innerRect, radius);
        g.SetClip(clipPath);
        g.DrawImage(inner, innerRect);
        g.ResetClip();

        // Subtle crisp glass border
        using var framePen = new Drawing.Pen(Drawing.Color.FromArgb(85, 255, 255, 255), 1.2f);
        g.DrawPath(framePen, clipPath);

        return result;
    }

    private static Drawing.RectangleF NormalizeRect(Drawing.PointF a, Drawing.PointF b)
    {
        float x = Math.Min(a.X, b.X);
        float y = Math.Min(a.Y, b.Y);
        return new Drawing.RectangleF(x, y, Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
    }

    private static Drawing2D.GraphicsPath CreateRoundedRectPath(Drawing.RectangleF rect, float radius)
    {
        float r = Math.Min(radius, Math.Min(rect.Width, rect.Height) / 2f);
        float d = r * 2f;
        var path = new Drawing2D.GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Drawing.Bitmap ResizeBitmap(Drawing.Bitmap source, int width, int height, bool fillOpaqueWhite)
    {
        var pixelFormat = fillOpaqueWhite
            ? DrawingImaging.PixelFormat.Format24bppRgb
            : DrawingImaging.PixelFormat.Format32bppArgb;

        var target = new Drawing.Bitmap(width, height, pixelFormat);
        using Drawing.Graphics g = Drawing.Graphics.FromImage(target);

        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = Drawing2D.SmoothingMode.HighQuality;
        g.PixelOffsetMode = Drawing2D.PixelOffsetMode.HighQuality;
        g.CompositingQuality = Drawing2D.CompositingQuality.HighQuality;

        g.Clear(fillOpaqueWhite ? Drawing.Color.White : Drawing.Color.Transparent);

        using var attrs = new DrawingImaging.ImageAttributes();
        attrs.SetWrapMode(Drawing2D.WrapMode.TileFlipXY);

        g.DrawImage(
            source,
            new Drawing.Rectangle(0, 0, width, height),
            0,
            0,
            source.Width,
            source.Height,
            Drawing.GraphicsUnit.Pixel,
            attrs);

        return target;
    }

    private static void SaveJpeg(Drawing.Bitmap bitmap, Stream output, int quality)
    {
        DrawingImaging.ImageCodecInfo? jpegCodec = DrawingImaging.ImageCodecInfo
            .GetImageEncoders()
            .FirstOrDefault(c => c.FormatID == DrawingImaging.ImageFormat.Jpeg.Guid);

        if (jpegCodec is null)
        {
            bitmap.Save(output, DrawingImaging.ImageFormat.Jpeg);
            return;
        }

        using var encoderParams = new DrawingImaging.EncoderParameters(1);
        using var qualityParam = new DrawingImaging.EncoderParameter(DrawingImaging.Encoder.Quality, (long)quality);
        encoderParams.Param[0] = qualityParam;
        bitmap.Save(output, jpegCodec, encoderParams);
    }

    private static byte[] EncodeMultiResolutionIco(Drawing.Bitmap source)
    {
        var frames = new List<(int Size, byte[] PngBytes)>(IcoFrameSizes.Length);

        foreach (int size in IcoFrameSizes)
        {
            using var canvas = new Drawing.Bitmap(size, size, DrawingImaging.PixelFormat.Format32bppArgb);
            using (Drawing.Graphics g = Drawing.Graphics.FromImage(canvas))
            {
                g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = Drawing2D.SmoothingMode.HighQuality;
                g.PixelOffsetMode = Drawing2D.PixelOffsetMode.HighQuality;
                g.CompositingQuality = Drawing2D.CompositingQuality.HighQuality;
                g.Clear(Drawing.Color.Transparent);

                double scale = Math.Min(size / (double)source.Width, size / (double)source.Height);
                int drawW = Math.Max(1, (int)Math.Round(source.Width * scale));
                int drawH = Math.Max(1, (int)Math.Round(source.Height * scale));
                int drawX = (size - drawW) / 2;
                int drawY = (size - drawH) / 2;

                g.DrawImage(source, new Drawing.Rectangle(drawX, drawY, drawW, drawH));
            }

            using var pngMs = new MemoryStream();
            canvas.Save(pngMs, DrawingImaging.ImageFormat.Png);
            frames.Add((size, pngMs.ToArray()));
        }

        using var icoMs = new MemoryStream();
        using (var bw = new BinaryWriter(icoMs, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            bw.Write((ushort)0);
            bw.Write((ushort)1);
            bw.Write((ushort)frames.Count);

            int offset = 6 + (16 * frames.Count);
            foreach ((int size, byte[] pngBytes) in frames)
            {
                byte dim = size >= 256 ? (byte)0 : (byte)size;
                bw.Write(dim);
                bw.Write(dim);
                bw.Write((byte)0);
                bw.Write((byte)0);
                bw.Write((ushort)1);
                bw.Write((ushort)32);
                bw.Write((uint)pngBytes.Length);
                bw.Write((uint)offset);
                offset += pngBytes.Length;
            }

            foreach ((_, byte[] pngBytes) in frames)
            {
                bw.Write(pngBytes);
            }
        }

        return icoMs.ToArray();
    }
}
