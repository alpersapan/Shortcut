using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;

namespace Shortcut.UI;

public static class AppIconProvider
{
    private static readonly Uri IconPackUri = new("pack://application:,,,/Shortcut;component/Assets/shortcut.ico", UriKind.Absolute);

    public static ImageSource GetWpfIcon()
    {
        var decoder = BitmapDecoder.Create(
            IconPackUri,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);

        BitmapFrame frame = decoder.Frames
            .OrderByDescending(f => f.PixelWidth)
            .First();

        if (frame.CanFreeze)
        {
            frame.Freeze();
        }

        return frame;
    }

    public static Drawing.Icon CreateTrayIcon()
    {
        var resourceInfo = Application.GetResourceStream(IconPackUri)
            ?? throw new InvalidOperationException("Embedded application icon 'Assets/shortcut.ico' could not be loaded.");

        using Stream stream = resourceInfo.Stream;
        using var fullIcon = new Drawing.Icon(stream);
        return new Drawing.Icon(fullIcon, new Drawing.Size(32, 32));
    }
}

