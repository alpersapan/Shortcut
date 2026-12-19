using Shortcut.Core;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace Shortcut.UI;

public sealed class TrayIconManager : IDisposable
{
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ContextMenuStrip _contextMenu;
    private readonly Drawing.Icon _trayIcon;
    private Drawing.Font? _boldMenuFont;
    private bool _disposed;

    public TrayIconManager(
        HotkeyDefinition hubHotkey,
        Action onOpenHub,
        Action onOpenSettings,
        Action onExit)
    {
        _trayIcon = AppIconProvider.CreateTrayIcon();
        _contextMenu = BuildContextMenu(hubHotkey, onOpenHub, onOpenSettings, onExit);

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

    private WinForms.ContextMenuStrip BuildContextMenu(
        HotkeyDefinition hubHotkey,
        Action onOpenHub,
        Action onOpenSettings,
        Action onExit)
    {
        var menu = new WinForms.ContextMenuStrip();

        _boldMenuFont = new Drawing.Font(menu.Font, Drawing.FontStyle.Bold);
        var hubItem = new WinForms.ToolStripMenuItem($"Shortcut Hub  ({hubHotkey.DisplayText})")
        {
            Font = _boldMenuFont
        };
        hubItem.Click += (_, _) => onOpenHub();
        menu.Items.Add(hubItem);

        var settingsItem = new WinForms.ToolStripMenuItem("Ayarlar");
        settingsItem.Click += (_, _) => onOpenSettings();
        menu.Items.Add(settingsItem);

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
        _boldMenuFont?.Dispose();
        _trayIcon.Dispose();
    }
}
