using Shortcut.Core;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace Shortcut.UI;

public sealed class TrayIconManager : IDisposable
{
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ContextMenuStrip _contextMenu;
    private readonly Drawing.Icon _trayIcon;
    private bool _disposed;

    public TrayIconManager(
        IReadOnlyList<ITool> tools,
        HotkeyDefinition hubHotkey,
        Action onOpenHub,
        Action<ITool> onOpenTool,
        Action onExit)
    {
        _trayIcon = AppIconProvider.CreateTrayIcon();
        _contextMenu = BuildContextMenu(tools, hubHotkey, onOpenHub, onOpenTool, onExit);

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _trayIcon,
            Text = $"Shortcut — {hubHotkey.DisplayText}",
            ContextMenuStrip = _contextMenu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, args) =>
        {
            if (args.Button == WinForms.MouseButtons.Left)
            {
                onOpenHub();
            }
        };
    }

    public void ShowBalloon(string title, string message, bool isWarning = false)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.ShowBalloonTip(
            4000,
            title,
            message,
            isWarning ? WinForms.ToolTipIcon.Warning : WinForms.ToolTipIcon.Info);
    }

    private static WinForms.ContextMenuStrip BuildContextMenu(
        IReadOnlyList<ITool> tools,
        HotkeyDefinition hubHotkey,
        Action onOpenHub,
        Action<ITool> onOpenTool,
        Action onExit)
    {
        var menu = new WinForms.ContextMenuStrip();

        var hubItem = new WinForms.ToolStripMenuItem($"Shortcut Hub  ({hubHotkey.DisplayText})")
        {
            Font = new Drawing.Font(menu.Font, Drawing.FontStyle.Bold)
        };
        hubItem.Click += (_, _) => onOpenHub();
        menu.Items.Add(hubItem);

        menu.Items.Add(new WinForms.ToolStripSeparator());

        foreach (ITool tool in tools)
        {
            ITool captured = tool;
            var toolItem = new WinForms.ToolStripMenuItem($"{captured.DisplayName}  ({captured.DefaultHotkey.DisplayText})");
            toolItem.Click += (_, _) => onOpenTool(captured);
            menu.Items.Add(toolItem);
        }

        menu.Items.Add(new WinForms.ToolStripSeparator());

        var startupItem = new WinForms.ToolStripMenuItem("Windows ile Başlat")
        {
            CheckOnClick = true,
            Checked = StartupManager.IsEnabled()
        };
        startupItem.Click += (_, _) =>
        {
            bool targetState = startupItem.Checked;
            if (!StartupManager.SetEnabled(targetState))
            {
                startupItem.Checked = StartupManager.IsEnabled();
            }
        };
        menu.Items.Add(startupItem);

        menu.Opening += (_, _) => startupItem.Checked = StartupManager.IsEnabled();

        menu.Items.Add(new WinForms.ToolStripSeparator());

        var exitItem = new WinForms.ToolStripMenuItem("Çıkış");
        exitItem.Click += (_, _) => onExit();
        menu.Items.Add(exitItem);

        return menu;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _contextMenu.Dispose();
        _trayIcon.Dispose();
    }
}
