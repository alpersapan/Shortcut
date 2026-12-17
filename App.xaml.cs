using System.Windows;
using System.Windows.Input;
using Shortcut.Core;
using Shortcut.Tools.HtmlViewer;
using Shortcut.Tools.PasswordGenerator;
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
    private HubWindow? _hubWindow;
    private PopupHostWindow? _popupHost;
    private ChordHintWindow? _chordHintWindow;
    private TrayIconManager? _trayIconManager;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(
                $"Shortcut beklenmeyen bir hatayla karşılaştı:\n\n{args.Exception.Message}",
                "Shortcut",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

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

        var registry = new ToolRegistry();
        registry.Register(new PasswordGeneratorTool(settings, settingsService));
        registry.Register(new XmlViewerTool());
        registry.Register(new HtmlViewerTool());

        _popupHost = new PopupHostWindow();
        _chordHintWindow = new ChordHintWindow();
        _hubWindow = new HubWindow(
            registry.Tools,
            HubHotkey,
            settings,
            settingsService,
            onSelectTool: tool => ActivateTool(tool, fromTrayClick: false),
            onExit: () => Dispatcher.Invoke(Shutdown));

        _hotkeyManager = new HotkeyManager();
        _hotkeyManager.ChordStateChanged += state =>
            Dispatcher.Invoke(() => _chordHintWindow.UpdateChordState(state));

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
                () => Dispatcher.Invoke(() => ActivateTool(capturedTool, fromTrayClick: false)),
                out string? error);

            if (!ok)
            {
                failedHotkeys.Add($"{capturedTool.DisplayName} ({capturedTool.DefaultHotkey.DisplayText}): {error}");
            }
        }

        _trayIconManager = new TrayIconManager(
            registry.Tools,
            HubHotkey,
            onOpenHub: () => Dispatcher.Invoke(() => ToggleHub(fromTrayClick: true)),
            onOpenTool: tool => Dispatcher.Invoke(() => ActivateTool(tool, fromTrayClick: false)),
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
                    Dispatcher.Invoke(() =>
                    {
                        _popupHost?.RequestClose();
                        _hubWindow?.ShowHub();
                    });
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

    private void ActivateTool(ITool tool, bool fromTrayClick)
    {
        _hubWindow?.Hide();

        if (tool.PresentationMode == ToolPresentationMode.Window)
        {
            if (!_toolWindows.TryGetValue(tool.Id, out ToolWindowHost? host))
            {
                host = new ToolWindowHost(tool);
                _toolWindows[tool.Id] = host;
            }

            host.ShowAndFocus();
            return;
        }

        if (_popupHost is null)
        {
            return;
        }

        if (fromTrayClick && _popupHost.WasJustHiddenRecently)
        {
            return;
        }

        _popupHost.ToggleTool(tool);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _wakeListenerCts?.Cancel();
        _wakeListenerCts?.Dispose();
        _wakeHubEvent?.Dispose();

        _hotkeyManager?.Dispose();
        _trayIconManager?.Dispose();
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
}
