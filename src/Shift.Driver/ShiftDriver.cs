using System.Text.Json;
using System.Text.Json.Serialization;
#if WINDOWS
using Shift.Driver.Windows;
#else
using Shift.Driver.Mac;
#endif

namespace Shift.Driver;

/// <summary>
/// Cross-platform façade for driving a running Shift browser through the OS accessibility tree.
/// Same API on Windows (UIA) and macOS (AX): attach, snapshot, then act on nodes by ref.
///
/// <para>Typical use:</para>
/// <code>
/// using var driver = ShiftDriver.Attach();
/// var json = driver.Snapshot();      // hand to an LLM, or parse in a test
/// driver.Click("e12");
/// </code>
/// </summary>
public sealed class ShiftDriver : IDisposable
{
    private readonly IShiftBackend _backend;

    private ShiftDriver(IShiftBackend backend) => _backend = backend;

    /// <summary>Attach to the running Shift browser using the platform's accessibility API.
    /// The target process must already be running; no debug port or automation flag is needed.</summary>
    public static ShiftDriver Attach(ShiftDriverOptions? options = null)
    {
        options ??= new ShiftDriverOptions();
        IShiftBackend backend =
#if WINDOWS
            new WindowsUiaBackend();
#else
            OperatingSystem.IsMacOS()
                ? new MacAxBackend()
                : throw new PlatformNotSupportedException(
                    "Shift.Driver supports Windows (UIA) and macOS (AX) only.");
#endif
        backend.Attach(options);
        return new ShiftDriver(backend);
    }

    /// <summary>The unified accessibility tree as a strongly-typed node.</summary>
    public SnapshotNode SnapshotTree() => _backend.Snapshot();

    /// <summary>The unified accessibility tree serialized to JSON (what the MCP layer returns).</summary>
    public string Snapshot() => JsonSerializer.Serialize(_backend.Snapshot(), JsonOptions);

    public void Click(string @ref) => _backend.Click(@ref);
    public void RightClick(string @ref) => _backend.RightClick(@ref);
    public void Type(string @ref, string text) => _backend.Type(@ref, text);
    public string? Read(string @ref) => _backend.Read(@ref);
    public bool WaitFor(ElementSpec spec, int? timeoutMs = null) => _backend.WaitFor(spec, timeoutMs);

    public void Dispose() => _backend.Dispose();

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}
