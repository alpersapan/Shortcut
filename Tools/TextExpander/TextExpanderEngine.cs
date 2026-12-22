using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Shortcut.Core;

namespace Shortcut.Tools.TextExpander;

public sealed class TextExpanderEngine : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;
    private const uint LlkhfInjected = 0x10;
    private const int MaxBufferLength = 48;

    private const int VkBack = 0x08;
    private const int VkTab = 0x09;
    private const int VkReturn = 0x0D;
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkCapital = 0x14;
    private const int VkEscape = 0x1B;
    private const int VkSpace = 0x20;
    private const int VkLeft = 0x25;
    private const int VkLShift = 0xA0;
    private const int VkRShift = 0xA1;
    private const int VkLControl = 0xA2;
    private const int VkRControl = 0xA3;
    private const int VkLMenu = 0xA4;
    private const int VkRMenu = 0xA5;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;
    private const ushort VkV = 0x56;

    private const uint InputKeyboard = 1;
    private const uint KeyEventFKeyUp = 0x0002;
    private const uint KeyEventFExtendedKey = 0x0001;

    private readonly AppSettings _settings;
    private readonly SettingsService _settingsService;
    private readonly Dispatcher _dispatcher;
    private readonly StringBuilder _buffer = new(MaxBufferLength + 8);
    private readonly LowLevelKeyboardProc _hookCallback;

    private IntPtr _hookHandle;
    private IntPtr _lastForegroundHwnd;
    private bool _isForegroundExcluded;
    private bool _isExpanding;
    private bool _disposed;

    public event Action<TextSnippet>? SnippetExpanded;

    public bool IsSuppressedByEditor { get; set; }

    public TextExpanderEngine(AppSettings settings, SettingsService settingsService, Dispatcher dispatcher)
    {
        _settings = settings;
        _settingsService = settingsService;
        _dispatcher = dispatcher;
        _hookCallback = HookProc;

        SyncHookState();
    }

    public void InvalidateForegroundCache() => _lastForegroundHwnd = IntPtr.Zero;

    public void ClearBuffer() => _buffer.Clear();

    /// <summary>
    /// Installs WH_KEYBOARD_LL only when TextExpander is enabled and has at least one active snippet.
    /// Completely unhooks when paused so background CPU / keystroke latency is zero.
    /// </summary>
    public void SyncHookState()
    {
        bool shouldBeHooked =
            !_disposed &&
            _settings.TextExpander.IsEnabled &&
            _settings.TextExpander.Snippets.Any(s => s is not null && s.IsEnabled && !string.IsNullOrWhiteSpace(s.Trigger));

        if (shouldBeHooked && _hookHandle == IntPtr.Zero)
        {
            InstallHook();
        }
        else if (!shouldBeHooked && _hookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
            _buffer.Clear();
        }
    }

    private void InstallHook()
    {
        _hookHandle = SetWindowsHookEx(WhKeyboardLl, _hookCallback, IntPtr.Zero, 0);
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 &&
            (wParam == (IntPtr)WmKeyDown || wParam == (IntPtr)WmSysKeyDown) &&
            !_isExpanding &&
            !IsSuppressedByEditor &&
            _settings.TextExpander.IsEnabled &&
            _settings.TextExpander.Snippets.Count > 0)
        {
            KbdLlHookStruct info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);

            // Ignore our own SendInput keystrokes
            if ((info.Flags & LlkhfInjected) == 0)
            {
                if (ProcessKeyDown((int)info.VkCode, info.ScanCode))
                {
                    return (IntPtr)1;
                }
            }
        }

        return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private bool ProcessKeyDown(int vkCode, uint scanCode)
    {
        IntPtr fgHwnd = GetForegroundWindow();
        if (fgHwnd != _lastForegroundHwnd)
        {
            _lastForegroundHwnd = fgHwnd;
            _buffer.Clear();
            _isForegroundExcluded = IsWindowProcessExcluded(fgHwnd);
        }

        if (_isForegroundExcluded)
        {
            return false;
        }

        // Ignore pure modifier presses
        if (vkCode is VkShift or VkLShift or VkRShift or VkControl or VkLControl or VkRControl
            or VkMenu or VkLMenu or VkRMenu or VkLWin or VkRWin or VkCapital)
        {
            return false;
        }

        bool winDown = IsKeyDown(VkLWin) || IsKeyDown(VkRWin);
        bool altGrDown = IsKeyDown(VkRMenu);
        bool ctrlDown = (IsKeyDown(VkLControl) || IsKeyDown(VkRControl)) && !altGrDown;
        bool altDown = IsKeyDown(VkLMenu) && !altGrDown;

        if (winDown || ctrlDown || altDown)
        {
            _buffer.Clear();
            return false;
        }

        // Handle Backspace
        if (vkCode == VkBack)
        {
            if (_buffer.Length > 0)
            {
                _buffer.Length--;
            }

            return false;
        }

        // Delimiter keys: Space or Tab triggers OnDelimiter snippets cleanly
        if (vkCode is VkSpace or VkTab)
        {
            if (_buffer.Length > 0)
            {
                TextSnippet? delimiterMatch = TextExpanderService.FindMatch(
                    _settings.TextExpander.Snippets,
                    _buffer.ToString(),
                    SnippetTriggerMode.OnDelimiter);

                if (delimiterMatch is not null)
                {
                    int backspaces = delimiterMatch.Trigger.Trim().Length;
                    _buffer.Clear();
                    ScheduleExpansion(delimiterMatch, backspaces);
                    return true; // Suppress the delimiter Space/Tab
                }
            }

            _buffer.Clear();
            return false;
        }

        // Enter / navigation / Escape reset the rolling buffer
        if (vkCode is VkReturn or VkEscape || (vkCode >= 0x21 && vkCode <= 0x28))
        {
            _buffer.Clear();
            return false;
        }

        // Translate virtual key to Unicode char using the foreground window's keyboard layout (TR-Q, TR-F, EN-US, etc.)
        string typed = TranslateToUnicode(vkCode, scanCode, fgHwnd);
        if (string.IsNullOrEmpty(typed))
        {
            return false;
        }

        _buffer.Append(typed);
        if (_buffer.Length > MaxBufferLength)
        {
            _buffer.Remove(0, _buffer.Length - MaxBufferLength);
        }

        TextSnippet? immediateMatch = TextExpanderService.FindMatch(
            _settings.TextExpander.Snippets,
            _buffer.ToString(),
            SnippetTriggerMode.Immediate);

        if (immediateMatch is not null)
        {
            // Suppressing the final key means we only need to backspace (trigger.Length - 1) already-typed characters.
            int backspaces = Math.Max(0, immediateMatch.Trigger.Trim().Length - typed.Length);
            _buffer.Clear();
            ScheduleExpansion(immediateMatch, backspaces);
            return true;
        }

        return false;
    }

    private bool IsWindowProcessExcluded(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || _settings.TextExpander.ExcludedProcesses.Count == 0)
        {
            return false;
        }

        try
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == (uint)Environment.ProcessId)
            {
                return false;
            }

            using Process proc = Process.GetProcessById((int)pid);
            return _settings.TextExpander.IsProcessExcluded(proc.ProcessName);
        }
        catch
        {
            return false;
        }
    }

    private void ScheduleExpansion(TextSnippet snippet, int backspaces)
    {
        if (_disposed || _dispatcher.HasShutdownStarted)
        {
            return;
        }

        _isExpanding = true;
        _dispatcher.BeginInvoke(
            DispatcherPriority.Send,
            async () =>
            {
                try
                {
                    await ExecuteExpansionAsync(snippet, backspaces);
                }
                catch
                {
                    // Never interrupt typing in another app with an unhandled modal dialog.
                }
                finally
                {
                    _isExpanding = false;
                }
            });
    }

    private async Task ExecuteExpansionAsync(TextSnippet snippet, int backspaces)
    {
        // Wait briefly if user is still releasing Shift/AltGr from the trigger character
        int waited = 0;
        while (waited < 160 && (IsKeyDown(VkShift) || IsKeyDown(VkControl) || IsKeyDown(VkMenu)))
        {
            await Task.Delay(15);
            waited += 15;
        }

        string? savedClipboardText = await TryGetClipboardTextAsync();

        ExpandedSnippetResult expanded = TextExpanderService.Expand(
            snippet.Content ?? string.Empty,
            _settings.PasswordGenerator,
            savedClipboardText);

        // 1. Place expanded text onto clipboard FIRST (hidden from Win+V history) before deleting trigger!
        string pasteText = expanded.Text.Replace("\n", Environment.NewLine);
        if (!await TrySetHiddenClipboardTextAsync(pasteText))
        {
            return;
        }

        // Release any still-held modifiers so Backspace / Ctrl+V / Left-Arrow aren't corrupted into Shift+Left or Ctrl+Shift+V.
        ReleaseHeldModifiers();

        // 2. Delete trigger text in target app
        if (backspaces > 0)
        {
            SendKeyRepeated(VkBack, backspaces, extended: false);
            await Task.Delay(20);
        }

        // 3. Paste via Ctrl+V
        SendCtrlV();

        // 4. Reposition caret if {imlec} was present
        if (expanded.LeftArrowStepsBack > 0)
        {
            await Task.Delay(45);
            SendKeyRepeated(VkLeft, expanded.LeftArrowStepsBack, extended: true);
        }

        // 5. Restore original clipboard (or clear so {sifre} never lingers) after target app has finished pasting
        await Task.Delay(140);
        if (savedClipboardText is not null)
        {
            await TrySetHiddenClipboardTextAsync(savedClipboardText);
        }
        else
        {
            await TryClearClipboardAsync();
        }

        // 6. Update usage stats after clipboard restoration so UI preview never contends with Ctrl+V
        snippet.UsageCount++;
        _settingsService.Save(_settings);
        SnippetExpanded?.Invoke(snippet);
    }

    private static string TranslateToUnicode(int vkCode, uint scanCode, IntPtr fgHwnd)
    {
        uint fgThreadId = fgHwnd != IntPtr.Zero
            ? GetWindowThreadProcessId(fgHwnd, out _)
            : 0;
        IntPtr layout = GetKeyboardLayout(fgThreadId);

        byte[] keyState = new byte[256];
        if (IsKeyDown(VkShift) || IsKeyDown(VkLShift) || IsKeyDown(VkRShift))
        {
            keyState[VkShift] = 0x80;
            keyState[VkLShift] = 0x80;
        }

        if (IsKeyDown(VkRMenu))
        {
            // AltGr on Turkish / European layouts maps to Ctrl + Alt
            keyState[VkControl] = 0x80;
            keyState[VkMenu] = 0x80;
            keyState[VkRMenu] = 0x80;
        }

        if ((GetKeyState(VkCapital) & 0x0001) != 0)
        {
            keyState[VkCapital] = 0x01;
        }

        var sb = new StringBuilder(8);
        // Flag 0x04 preserves dead-key state on Windows 10 1607+
        int count = ToUnicodeEx((uint)vkCode, scanCode, keyState, sb, sb.Capacity, 0x04, layout);
        if (count > 0)
        {
            string result = sb.ToString(0, count);
            if (!char.IsControl(result[0]))
            {
                return result;
            }
        }

        return string.Empty;
    }

    private static async Task<string?> TryGetClipboardTextAsync()
    {
        for (int i = 0; i < 4; i++)
        {
            try
            {
                return Clipboard.ContainsText() ? Clipboard.GetText() : null;
            }
            catch (COMException)
            {
                await Task.Delay(15);
            }
        }

        return null;
    }

    private static async Task<bool> TrySetHiddenClipboardTextAsync(string text)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                var data = new DataObject();
                data.SetData(DataFormats.UnicodeText, text, autoConvert: true);
                data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(BitConverter.GetBytes(1)));
                data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
                data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
                Clipboard.SetDataObject(data, true);
                return true;
            }
            catch (COMException)
            {
                await Task.Delay(20);
            }
        }

        return false;
    }

    private static async Task TryClearClipboardAsync()
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Clipboard.Clear();
                return;
            }
            catch (COMException)
            {
                await Task.Delay(20);
            }
        }
    }

    private static void ReleaseHeldModifiers()
    {
        var ups = new List<Input>(6);
        ushort[] modVks = [VkLShift, VkRShift, VkLControl, VkRControl, VkLMenu, VkRMenu];
        foreach (ushort vk in modVks)
        {
            if (IsKeyDown(vk))
            {
                uint flags = KeyEventFKeyUp | (vk is VkRControl or VkRMenu ? KeyEventFExtendedKey : 0);
                ups.Add(CreateKeyInput(vk, flags));
            }
        }

        if (ups.Count > 0)
        {
            SendInput((uint)ups.Count, ups.ToArray(), Marshal.SizeOf<Input>());
        }
    }

    private static void SendKeyRepeated(ushort vk, int count, bool extended)
    {
        var inputs = new Input[count * 2];
        uint extFlag = extended ? KeyEventFExtendedKey : 0;

        for (int i = 0; i < count; i++)
        {
            inputs[i * 2] = CreateKeyInput(vk, extFlag);
            inputs[(i * 2) + 1] = CreateKeyInput(vk, extFlag | KeyEventFKeyUp);
        }

        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    private static void SendCtrlV()
    {
        Input[] inputs =
        [
            CreateKeyInput(VkControl, 0),
            CreateKeyInput(VkV, 0),
            CreateKeyInput(VkV, KeyEventFKeyUp),
            CreateKeyInput(VkControl, KeyEventFKeyUp)
        ];

        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    private static Input CreateKeyInput(ushort vk, uint flags) =>
        new()
        {
            Type = InputKeyboard,
            Union = new InputUnion
            {
                Keyboard = new KeyboardInput
                {
                    Vk = vk,
                    Scan = 0,
                    Flags = flags,
                    Time = 0,
                    ExtraInfo = IntPtr.Zero
                }
            }
        };

    private static bool IsKeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_hookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr DwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Union;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Vk;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(
        uint wVirtKey,
        uint wScanCode,
        byte[] lpKeyState,
        [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pwszBuff,
        int cchBuff,
        uint wFlags,
        IntPtr dwhkl);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);
}

