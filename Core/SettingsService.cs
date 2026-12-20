using System.IO;
using System.Text.Json;
using Shortcut.Tools.PasswordGenerator;
using Shortcut.Tools.TextExpander;

namespace Shortcut.Core;

public sealed class AppSettings
{
    public bool ShowStartupNotification { get; set; } = true;
    public bool AutoCheckUpdates { get; set; } = true;
    public PasswordOptions PasswordGenerator { get; set; } = new();
    public List<string> RecentColors { get; set; } = [];
    public TextExpanderSettings TextExpander { get; set; } = new();
    public List<string> CollapsedCategories { get; set; } = [];
    public List<string> PinnedToolIds { get; set; } = [];
}

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;

    public SettingsService()
    {
        string appDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Shortcut");
        _filePath = Path.Combine(appDataDir, "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                var fresh = new AppSettings();
                fresh.TextExpander.EnsureDefaults();
                return fresh;
            }

            string json = File.ReadAllText(_filePath);
            AppSettings? settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            settings ??= new AppSettings();
            settings.PasswordGenerator ??= new PasswordOptions();
            settings.PasswordGenerator.Normalize();
            settings.RecentColors ??= [];
            settings.TextExpander ??= new TextExpanderSettings();
            settings.TextExpander.EnsureDefaults();
            settings.CollapsedCategories ??= [];
            settings.PinnedToolIds ??= [];
            return settings;
        }
        catch
        {
            var fallback = new AppSettings();
            fallback.TextExpander.EnsureDefaults();
            return fallback;
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            string? directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = JsonSerializer.Serialize(settings, JsonOptions);
            string tempPath = _filePath + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _filePath, overwrite: true);
        }
        catch
        {
            // Swallow IO errors silently so settings persistence never disrupts tool usage.
        }
    }
}

