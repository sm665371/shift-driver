namespace Shift.Driver;

/// <summary>
/// The per-OS accessibility backend. One implementation per platform
/// (<c>Windows/WindowsUiaBackend</c>, <c>Mac/MacAxBackend</c>); both produce the same
/// <see cref="SnapshotNode"/> shape and honor the same verbs, so <see cref="ShiftDriver"/> and
/// its callers never branch on OS.
/// </summary>
public interface IShiftBackend : IDisposable
{
    /// <summary>Attach to the running Shift window/app described by <paramref name="options"/>.</summary>
    void Attach(ShiftDriverOptions options);

    /// <summary>Walk the unified accessibility tree (native chrome + web-UI shell + page content)
    /// into a pruned, ref-tagged snapshot. Refs are (re)assigned on every call.</summary>
    SnapshotNode Snapshot();

    /// <summary>Invoke/click the element for <paramref name="ref"/> (press action / invoke pattern).</summary>
    void Click(string @ref);

    /// <summary>Open the native context menu for the element, then wait for it to appear.</summary>
    void RightClick(string @ref);

    /// <summary>Set the element's value (falls back to focus + synthesized typing).</summary>
    void Type(string @ref, string text);

    /// <summary>Read the element's text/value.</summary>
    string? Read(string @ref);

    /// <summary>Poll until an element matching <paramref name="spec"/> is present, enabled and
    /// on-screen. Returns false on timeout.</summary>
    bool WaitFor(ElementSpec spec, int? timeoutMs);
}
