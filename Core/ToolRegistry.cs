namespace Shortcut.Core;

public sealed class ToolRegistry
{
    private readonly List<ITool> _tools = [];

    public IReadOnlyList<ITool> Tools => _tools;

    public void Register(ITool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);

        if (_tools.Any(existing => string.Equals(existing.Id, tool.Id, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"Tool with id '{tool.Id}' is already registered.");
        }

        _tools.Add(tool);
    }

    public ITool? GetById(string id) =>
        _tools.FirstOrDefault(tool => string.Equals(tool.Id, id, StringComparison.OrdinalIgnoreCase));
}

