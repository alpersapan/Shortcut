using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Shortcut.Core;

public sealed record ChordOption(Key Key, string Label, Action Callback);

public sealed record ChordStateChangedEventArgs(
    bool IsActive,
    string PrefixDisplay,
    IReadOnlyList<ChordOption> Options);

public sealed class HotkeyManager : IDisposable
{
    private const int WmHotkey = 0x0312;
    private static readonly IntPtr HwndMessage = new(-3);
    private static readonly TimeSpan ChordTimeout = TimeSpan.FromSeconds(2.5);

    private readonly HwndSource _messageWindow;
    private readonly Dictionary<int, Action> _callbacks = [];
    private readonly Dictionary<HotkeyDefinition, List<ChordOption>> _chordGroups = [];
    private readonly List<int> _activeChordHotkeyIds = [];
    private readonly DispatcherTimer _chordTimer;

    private int _nextId = 1;
    private bool _disposed;

    public event Action<ChordStateChangedEventArgs>? ChordStateChanged;

    public HotkeyManager()
    {
        var parameters = new HwndSourceParameters("ShortcutHotkeySink")
        {
            Width = 0,
            Height = 0,
            ParentWindow = HwndMessage,
            WindowStyle = 0
        };

        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);

        _chordTimer = new DispatcherTimer { Interval = ChordTimeout };
        _chordTimer.Tick += (_, _) => CancelActiveChord();
    }

    public bool Register(HotkeyDefinition hotkey, string label, Action callback, out string? errorMessage)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!hotkey.IsChord)
        {
            return RegisterSingle(hotkey, callback, out errorMessage);
        }

        HotkeyDefinition prefix = hotkey.GetPrefix();
        Key followUpKey = hotkey.ChordKey!.Value;

        if (!_chordGroups.TryGetValue(prefix, out List<ChordOption>? group))
        {
            group = [];
            if (!RegisterSingle(prefix, () => ActivateChord(prefix), out errorMessage))
            {
                return false;
            }

            _chordGroups[prefix] = group;
        }

        group.Add(new ChordOption(followUpKey, label, callback));
        errorMessage = null;
        return true;
    }

    public void UnregisterAll()
    {
        CancelActiveChord();

        foreach (int id in _callbacks.Keys)
        {
            UnregisterHotKey(_messageWindow.Handle, id);
        }

        _callbacks.Clear();
        _chordGroups.Clear();
    }

    private bool RegisterSingle(HotkeyDefinition hotkey, Action callback, out string? errorMessage)
    {
        int id = _nextId++;
        bool registered = RegisterHotKey(
            _messageWindow.Handle,
            id,
            hotkey.ToWin32Modifiers(),
            hotkey.ToVirtualKey());

        if (!registered)
        {
            int win32Error = Marshal.GetLastWin32Error();
            errorMessage = new Win32Exception(win32Error).Message;
            return false;
        }

        _callbacks[id] = callback;
        errorMessage = null;
        return true;
    }

    private void ActivateChord(HotkeyDefinition prefix)
    {
        CancelActiveChord();

        if (!_chordGroups.TryGetValue(prefix, out List<ChordOption>? options) || options.Count == 0)
        {
            return;
        }

        // Register each follow-up key both with the original prefix modifiers (in case user keeps holding Ctrl+Alt)
        // and without modifiers (in case user released Ctrl+Alt+F and tapped X).
        foreach (ChordOption option in options)
        {
            ChordOption captured = option;
            Action trigger = () =>
            {
                CancelActiveChord();
                captured.Callback();
            };

            TryRegisterTemporaryChordKey(ModifierKeys.None, captured.Key, trigger);
            TryRegisterTemporaryChordKey(prefix.Modifiers, captured.Key, trigger);
        }

        // Allow Escape to cancel chord mode immediately.
        TryRegisterTemporaryChordKey(ModifierKeys.None, Key.Escape, CancelActiveChord);

        _chordTimer.Start();
        ChordStateChanged?.Invoke(new ChordStateChangedEventArgs(true, prefix.DisplayText, options.ToArray()));
    }

    private void TryRegisterTemporaryChordKey(ModifierKeys modifiers, Key key, Action callback)
    {
        int id = _nextId++;
        bool ok = RegisterHotKey(
            _messageWindow.Handle,
            id,
            HotkeyDefinition.ToWin32Modifiers(modifiers),
            HotkeyDefinition.ToVirtualKey(key));

        if (ok)
        {
            _callbacks[id] = callback;
            _activeChordHotkeyIds.Add(id);
        }
    }

    private void CancelActiveChord()
    {
        bool hadActive = _activeChordHotkeyIds.Count > 0 || _chordTimer.IsEnabled;
        _chordTimer.Stop();

        foreach (int id in _activeChordHotkeyIds)
        {
            UnregisterHotKey(_messageWindow.Handle, id);
            _callbacks.Remove(id);
        }

        _activeChordHotkeyIds.Clear();

        if (hadActive)
        {
            ChordStateChanged?.Invoke(new ChordStateChangedEventArgs(false, string.Empty, []));
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey)
        {
            int id = wParam.ToInt32();
            if (_callbacks.TryGetValue(id, out Action? callback))
            {
                handled = true;
                callback();
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterAll();
        _messageWindow.RemoveHook(WndProc);
        _messageWindow.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
