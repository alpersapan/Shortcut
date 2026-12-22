using Microsoft.Win32;

namespace Shortcut.Core;

public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "Shortcut";

    public static bool IsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(AppValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// If Windows startup is already enabled, updates the HKCU Run path when the executable
    /// was moved/copied to a different folder (e.g. from Downloads to Program Files).
    /// </summary>
    public static void RefreshPathIfEnabled()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                return;
            }

            // Skip developer host builds under bin\Debug or bin\Release
            string fullUpper = System.IO.Path.GetFullPath(exePath).ToUpperInvariant();
            if (fullUpper.Contains(@"\BIN\DEBUG\", StringComparison.Ordinal) ||
                fullUpper.Contains(@"\BIN\RELEASE\", StringComparison.Ordinal))
            {
                return;
            }

            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key?.GetValue(AppValueName) is not string existing || string.IsNullOrWhiteSpace(existing))
            {
                return;
            }

            string desired = $"\"{exePath}\"";
            if (!string.Equals(existing.Trim(), desired, StringComparison.OrdinalIgnoreCase))
            {
                key.SetValue(AppValueName, desired);
            }
        }
        catch
        {
            // Ignore registry access issues on startup.
        }
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                return false;
            }

            if (enabled)
            {
                string? exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    return false;
                }

                key.SetValue(AppValueName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(AppValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }
}

