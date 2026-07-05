namespace Shift.Driver;

/// <summary>
/// Tuning knobs for <see cref="ShiftDriver"/>. Sensible defaults are provided; override only
/// what you need. Shared across the Windows (UIA) and macOS (AX) backends.
/// </summary>
public sealed class ShiftDriverOptions
{
    /// <summary>Substring matched case-insensitively against the process name of candidate
    /// top-level windows / applications. Shift's browser process is the attach target.</summary>
    public string ProcessNameContains { get; set; } = "shift";

    /// <summary>Optional substring matched against the window title, to disambiguate when more
    /// than one Shift window is open.</summary>
    public string? WindowTitleContains { get; set; }

    /// <summary>Maximum tree depth walked when building a snapshot. Guards against runaway walks
    /// of very deep web documents.</summary>
    public int MaxDepth { get; set; } = 40;

    /// <summary>Drop off-screen nodes from the snapshot. Keeps the tree small and relevant.</summary>
    public bool PruneOffscreen { get; set; } = true;

    /// <summary>Poll interval (ms) for condition-based waits (WaitFor / context-menu waits).</summary>
    public int PollIntervalMs { get; set; } = 100;

    /// <summary>Default timeout (ms) for condition-based waits.</summary>
    public int DefaultTimeoutMs { get; set; } = 5000;
}
