namespace Shift.Driver;

/// <summary>
/// A backend-agnostic way to describe an element for <see cref="ShiftDriver.WaitFor"/> and for
/// re-locating a stale ref. Any set field must match; unset fields are ignored.
/// </summary>
public sealed class ElementSpec
{
    /// <summary>Author id — DOM <c>id</c> (UIA AutomationId / AX identifier).</summary>
    public string? Id { get; init; }

    /// <summary>Accessible name (aria-label / text).</summary>
    public string? Name { get; init; }

    /// <summary>Normalized role name (e.g. "button", "textbox"), matched case-insensitively.</summary>
    public string? Role { get; init; }
}
