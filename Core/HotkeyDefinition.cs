using System.Windows.Input;

namespace Shortcut.Core;

public sealed record HotkeyDefinition(ModifierKeys Modifiers, Key Key, Key? ChordKey = null)
{
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    public bool IsChord => ChordKey.HasValue;

    public HotkeyDefinition GetPrefix() => new(Modifiers, Key);

    public uint ToWin32Modifiers() => ToWin32Modifiers(Modifiers);

    public static uint ToWin32Modifiers(ModifierKeys modifiers)
    {
        uint flags = ModNoRepeat;
        if (modifiers.HasFlag(ModifierKeys.Control)) flags |= ModControl;
        if (modifiers.HasFlag(ModifierKeys.Alt)) flags |= ModAlt;
        if (modifiers.HasFlag(ModifierKeys.Shift)) flags |= ModShift;
        if (modifiers.HasFlag(ModifierKeys.Windows)) flags |= ModWin;
        return flags;
    }

    public uint ToVirtualKey() => (uint)KeyInterop.VirtualKeyFromKey(Key);

    public static uint ToVirtualKey(Key key) => (uint)KeyInterop.VirtualKeyFromKey(key);

    public string DisplayText
    {
        get
        {
            var parts = new List<string>(5);
            if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            parts.Add(Key.ToString());
            if (ChordKey.HasValue)
            {
                parts.Add(ChordKey.Value.ToString());
            }

            return string.Join(" + ", parts);
        }
    }
}
