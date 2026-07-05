using FlaUI.Core.AutomationElements;

namespace Shift.Driver.Windows;

/// <summary>An element captured in a snapshot, plus the identity needed to re-find it if the live
/// UIA handle goes stale between snapshot and action.</summary>
internal sealed class RegisteredUiaElement
{
    public required AutomationElement Element { get; init; }
    public string? AutomationId { get; init; }
    public string? Name { get; init; }
    public string? Role { get; init; }
}

/// <summary>Maps snapshot refs ("e1", "e2", ...) to live UIA elements. Rebuilt every snapshot.</summary>
internal sealed class UiaRefRegistry
{
    private readonly Dictionary<string, RegisteredUiaElement> _map = new(StringComparer.Ordinal);
    private int _counter;

    public string Register(AutomationElement element, string? automationId, string? name, string? role)
    {
        var @ref = "e" + (++_counter);
        _map[@ref] = new RegisteredUiaElement
        {
            Element = element,
            AutomationId = automationId,
            Name = name,
            Role = role,
        };
        return @ref;
    }

    public bool TryGet(string @ref, out RegisteredUiaElement registered) => _map.TryGetValue(@ref, out registered!);

    public void Clear()
    {
        _map.Clear();
        _counter = 0;
    }
}
