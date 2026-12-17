using System.Runtime.InteropServices;
using System.Windows;

namespace Shortcut.Core;

public static class ClipboardHelper
{
    public static bool TrySetText(string text)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, true);
                return true;
            }
            catch (COMException)
            {
                Thread.Sleep(25);
            }
        }

        return false;
    }
}

