namespace Shortcut.Core;

public static class ToolBridge
{
    public static event Action<string, string?>? SendToTextDiffRequested;

    public static void SendToTextDiff(string content, string? sourceLabel = null)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return;
        }

        SendToTextDiffRequested?.Invoke(content, sourceLabel);
    }
}

