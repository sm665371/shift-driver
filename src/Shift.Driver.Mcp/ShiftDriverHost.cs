using Shift.Driver;

namespace Shift.Driver.Mcp;

/// <summary>Holds the live <see cref="ShiftDriver"/> across MCP tool calls (one attachment at a time).</summary>
public sealed class ShiftDriverHost : IDisposable
{
    private readonly object _gate = new();
    private ShiftDriver? _driver;

    public ShiftDriver Require() =>
        _driver ?? throw new InvalidOperationException("Not attached to Shift. Call shift_attach first.");

    public string Attach(string? processNameContains, string? windowTitleContains)
    {
        lock (_gate)
        {
            _driver?.Dispose();
            var options = new ShiftDriverOptions();
            if (!string.IsNullOrWhiteSpace(processNameContains)) options.ProcessNameContains = processNameContains;
            if (!string.IsNullOrWhiteSpace(windowTitleContains)) options.WindowTitleContains = windowTitleContains;
            _driver = ShiftDriver.Attach(options);
            return "attached";
        }
    }

    public void Dispose() => _driver?.Dispose();
}
