using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Shortcut.Core;
using Shortcut.Tools.ColorPicker;
using Shortcut.Tools.HtmlViewer;
using Shortcut.Tools.JsonViewer;
using Shortcut.Tools.LiveMagnifier;
using Shortcut.Tools.PasswordGenerator;
using Shortcut.Tools.PresentationPointer;
using Shortcut.Tools.ScreenCapture;
using Shortcut.Tools.ScreenRuler;
using Shortcut.Tools.TextDiff;
using Shortcut.Tools.TextExpander;
using Shortcut.Tools.TextTools;
using Shortcut.Tools.XmlViewer;
using Shortcut.UI;

namespace Shortcut;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\Shortcut.MiniTool.SingleInstance";
    private const string WakeHubEventName = @"Local\Shortcut.MiniTool.WakeHub";
    private static readonly HotkeyDefinition HubHotkey = new(ModifierKeys.Control | ModifierKeys.Alt, Key.Space);

    private readonly Dictionary<string, ToolWindowHost> _toolWindows = new(StringComparer.OrdinalIgnoreCase);

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _wakeHubEvent;
    private CancellationTokenSource? _wakeListenerCts;
    private HotkeyManager? _hotkeyManager;
    private TextExpanderEngine? _textExpanderEngine;
    private HubWindow? _hubWindow;
    private PopupHostWindow? _popupHost;
    private ChordHintWindow? _chordHintWindow;
    private TrayIconManager? _trayIconManager;
    private DispatcherTimer? _idleMemoryTrimTimer;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            CrashLogger.Log("UI", args.Exception);
            MessageBox.Show(
                $"Shortcut beklenmeyen bir hatayla karşılaştı:\n\n{args.Exception.Message}",
                "Shortcut",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            CrashLogger.Log("AppDomain", args.ExceptionObject as Exception);

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            CrashLogger.Log("UnobservedTask", args.Exception);
            args.SetObserved();
        };

        StartupManager.RefreshPathIfEnabled();

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool isFirstInstance);
        if (!isFirstInstance)
        {
            // Signal the already-running instance to open Shortcut Hub so double-clicking the .exe gives immediate feedback.
            if (EventWaitHandle.TryOpenExisting(WakeHubEventName, out EventWaitHandle? existingEvent))
            {
                using (existingEvent)
                {
                    existingEvent.Set();
                }
            }

            Shutdown();
            return;
        }

        StartWakeHubListener();

        var settingsService = new SettingsService();
        AppSettings settings = settingsService.Load();

        _textExpanderEngine = new TextExpanderEngine(settings, settingsService, Dispatcher);

        var registry = new ToolRegistry();
        registry.Register(new PasswordGeneratorTool(settings, settingsService));
        registry.Register(new TextExpanderTool(settings, settingsService, _textExpanderEngine));
        registry.Register(new TextToolsTool());
        registry.Register(new ColorPickerTool(settings, settingsService));
        registry.Register(new ScreenRulerTool());
        registry.Register(new ScreenCaptureTool());
        registry.Register(new PresentationPointerTool());
        registry.Register(new LiveMagnifierTool());
        var textDiffTool = new TextDiffTool();

        registry.Register(new XmlViewerTool());
        registry.Register(new HtmlViewerTool());
        registry.Register(new JsonViewerTool());
        registry.Register(textDiffTool);

        ToolBridge.SendToTextDiffRequested += (content, label) =>
            Dispatcher.Invoke(() =>
            {
                if (Dispatcher.HasShutdownStarted)
                {
                    return;
                }

                ActivateTool(textDiffTool, fromTrayClick: false);
                textDiffTool.ReceiveIncomingContent(content, label);
            });

        _idleMemoryTrimTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _idleMemoryTrimTimer.Tick += (_, _) =>
        {
            _idleMemoryTrimTimer.Stop();
            TrimWorkingSetIfIdle();
        };

        // PopupHostWindow and ChordHintWindow are created lazily on first use to minimize startup RAM.
        _hubWindow = new HubWindow(
            registry.Tools,
            HubHotkey,
            settings,
            settingsService,
            onSelectTool: tool => ActivateTool(tool, fromTrayClick: false),
            onExit: () => Dispatcher.Invoke(Shutdown));
        _hubWindow.Hidden += ScheduleIdleMemoryTrim;

        _hotkeyManager = new HotkeyManager();
        _hotkeyManager.ChordStateChanged += state =>
            Dispatcher.Invoke(() =>
            {
                if (!state.IsActive && _chordHintWindow is null)
                {
                    return;
                }

                _chordHintWindow ??= new ChordHintWindow();
                _chordHintWindow.UpdateChordState(state);
            });

        var failedHotkeys = new List<string>();

        if (!_hotkeyManager.Register(
                HubHotkey,
                "Shortcut Hub",
                () => Dispatcher.Invoke(() => ToggleHub(fromTrayClick: false)),
                out string? hubError))
        {
            failedHotkeys.Add($"Shortcut Hub ({HubHotkey.DisplayText}): {hubError}");
        }

        foreach (ITool tool in registry.Tools)
        {
            ITool capturedTool = tool;
            bool ok = _hotkeyManager.Register(
                capturedTool.DefaultHotkey,
                capturedTool.DisplayName,
                () => Dispatcher.Invoke(() => ActivateTool(capturedTool, fromTrayClick: false, fromHotkey: true)),
                out string? error);

            if (!ok)
            {
                failedHotkeys.Add($"{capturedTool.DisplayName} ({capturedTool.DefaultHotkey.DisplayText}): {error}");
            }
        }

        _trayIconManager = new TrayIconManager(
            HubHotkey,
            onOpenHub: () => Dispatcher.Invoke(() => ToggleHub(fromTrayClick: true)),
            onOpenSettings: () => Dispatcher.Invoke(OpenSettings),
            onExit: () => Dispatcher.Invoke(Shutdown));

        if (failedHotkeys.Count > 0)
        {
            _trayIconManager.ShowBalloon(
                "Shortcut — Kısayol Çakışması",
                string.Join(Environment.NewLine, failedHotkeys),
                isWarning: true);
        }
        else if (settings.ShowStartupNotification)
        {
            _trayIconManager.ShowBalloon(
                "Shortcut çalışıyor",
                $"Arka planda hazır. Tepsi ikonuna tıklayın veya {HubHotkey.DisplayText} ile Hub'ı açın.");
        }

        if (settings.AutoCheckUpdates)
        {
            _ = CheckForUpdatesOnStartupAsync();
        }
    }

    private async Task CheckForUpdatesOnStartupAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(6));
            if (Dispatcher.HasShutdownStarted)
            {
                return;
            }

            UpdateCheckResult result = await UpdateService.CheckForUpdatesAsync();
            if (result.Succeeded && result.HasUpdate && result.Update is not null && !Dispatcher.HasShutdownStarted)
            {
                Dispatcher.Invoke(() =>
                {
                    _hubWindow?.NotifyAvailableUpdate(result.Update);
                    _trayIconManager?.ShowBalloon(
                        $"Shortcut yeni sürüm hazır ({UpdateService.FormatVersion(result.Update.LatestVersion)})",
                        "Hub → Ayarlar bölümünden tek tıkla güncelleyebilirsiniz.");
                });
            }
        }
        catch
        {
            // Ignore silent startup update check failures (offline, firewall, etc.).
        }
    }

    private void StartWakeHubListener()
    {
        _wakeHubEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeHubEventName);
        _wakeListenerCts = new CancellationTokenSource();
        CancellationToken token = _wakeListenerCts.Token;

        _ = Task.Run(() =>
        {
            WaitHandle[] handles = [_wakeHubEvent, token.WaitHandle];
            while (!token.IsCancellationRequested)
            {
                int signaled = WaitHandle.WaitAny(handles);
                if (signaled == 0 && !token.IsCancellationRequested)
                {
                    try
                    {
                        Dispatcher.Invoke(() =>
                        {
                            _popupHost?.RequestClose();
                            _hubWindow?.ShowHub();
                        });
                    }
                    catch (OperationCanceledException)
                    {
                        // App shutting down.
                    }
                }
            }
        }, token);
    }

    private void ToggleHub(bool fromTrayClick)
    {
        if (_hubWindow is null)
        {
            return;
        }

        if (fromTrayClick && _hubWindow.WasJustHiddenRecently)
        {
            return;
        }

        _popupHost?.RequestClose();
        _hubWindow.Toggle();
    }

    private void OpenSettings()
    {
        if (_hubWindow is null)
        {
            return;
        }

        _popupHost?.RequestClose();
        _hubWindow.ShowHub(openSettings: true);
    }

    private async void ActivateTool(ITool tool, bool fromTrayClick, bool fromHotkey = false)
    {
        bool hubWasVisible = _hubWindow?.IsVisible == true;
        _hubWindow?.Hide();

        if (tool.PresentationMode == ToolPresentationMode.Direct)
        {
            if (hubWasVisible)
            {
                await Task.Delay(90);
            }

            tool.ExecuteDirect(DirectToolHost.Instance);
            return;
        }

        if (tool.PresentationMode == ToolPresentationMode.Window)
        {
            _idleMemoryTrimTimer?.Stop();
            if (!_toolWindows.TryGetValue(tool.Id, out ToolWindowHost? host))
            {
                host = new ToolWindowHost(tool);
                host.Hidden += ScheduleIdleMemoryTrim;
                _toolWindows[tool.Id] = host;
            }

            if (fromHotkey && tool is ScreenCaptureTool captureTool)
            {
                bool hostWasVisible = host.IsVisible;
                if (hostWasVisible)
                {
                    host.Hide();
                }

                bool captured = await captureTool.CaptureRegionDirectAsync(waitBeforeCapture: hubWasVisible || hostWasVisible);
                if (captured)
                {
                    host.ShowAndFocus();
                }
                else
                {
                    ScheduleIdleMemoryTrim();
                }

                return;
            }

            host.ShowAndFocus();
            return;
        }

        _popupHost ??= new PopupHostWindow();

        if (fromTrayClick && _popupHost.WasJustHiddenRecently)
        {
            return;
        }

        _popupHost.ToggleTool(tool);
    }

    private void ScheduleIdleMemoryTrim()
    {
        if (_idleMemoryTrimTimer is null || Dispatcher.HasShutdownStarted)
        {
            return;
        }

        _idleMemoryTrimTimer.Stop();
        _idleMemoryTrimTimer.Start();
    }

    private void TrimWorkingSetIfIdle()
    {
        if ((_hubWindow?.IsVisible == true) ||
            (_popupHost?.IsVisible == true) ||
            _toolWindows.Values.Any(w => w.IsVisible))
        {
            return;
        }

        GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
        SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
    }

    private sealed class DirectToolHost : IToolHost
    {
        public static DirectToolHost Instance { get; } = new();
        public void RequestClose() { }
        public bool CopyText(string text) => ClipboardHelper.TrySetText(text);
        public bool CopyTextAndClose(string text) => ClipboardHelper.TrySetText(text);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _idleMemoryTrimTimer?.Stop();
        _wakeListenerCts?.Cancel();
        _wakeListenerCts?.Dispose();
        _wakeHubEvent?.Dispose();

        _textExpanderEngine?.Dispose();
        _hotkeyManager?.Dispose();
        _trayIconManager?.Dispose();
        PinnedSnipWindow.CloseAll();
        PresentationPointerTool.CloseSession();
        LiveMagnifierTool.CloseSession();
        _chordHintWindow?.CloseForShutdown();
        _hubWindow?.CloseForShutdown();
        _popupHost?.CloseForShutdown();

        foreach (ToolWindowHost window in _toolWindows.Values)
        {
            window.CloseForShutdown();
        }

        _toolWindows.Clear();

        if (_singleInstanceMutex is not null)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not owned if exiting early on duplicate instance.
            }

            _singleInstanceMutex.Dispose();
        }

        base.OnExit(e);
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minWorkingSetSize, IntPtr maxWorkingSetSize);
}
