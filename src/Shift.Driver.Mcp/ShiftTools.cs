using System.ComponentModel;
using ModelContextProtocol.Server;
using Shift.Driver;

namespace Shift.Driver.Mcp;

/// <summary>
/// The MCP tool surface — the same verb set on Windows and macOS. An LLM's whole mental model is:
/// attach → snapshot → act on nodes by ref → snapshot again.
/// </summary>
[McpServerToolType]
public sealed class ShiftTools
{
    private readonly ShiftDriverHost _host;

    public ShiftTools(ShiftDriverHost host) => _host = host;

    [McpServerTool(Name = "shift_attach")]
    [Description("Attach to a running Shift browser via the OS accessibility API (UIA on Windows, AX on macOS). Shift must already be running; no debug port or automation flag is required.")]
    public string Attach(
        [Description("Substring of the process name to match (default 'shift').")] string? processNameContains = null,
        [Description("Optional substring of the window title, to disambiguate multiple windows.")] string? windowTitleContains = null)
        => _host.Attach(processNameContains, windowTitleContains);

    [McpServerTool(Name = "shift_snapshot")]
    [Description("Return a pruned, ref-tagged accessibility snapshot of Shift as JSON — native chrome, the web-UI shell, and page content in one tree. Act on nodes by their 'ref'.")]
    public string Snapshot() => _host.Require().Snapshot();

    [McpServerTool(Name = "shift_click")]
    [Description("Click/invoke the element identified by its snapshot ref.")]
    public string Click([Description("A ref from the latest snapshot, e.g. 'e12'.")] string @ref)
    {
        _host.Require().Click(@ref);
        return "ok";
    }

    [McpServerTool(Name = "shift_right_click")]
    [Description("Right-click the element by ref and wait for the native context menu to open. Call shift_snapshot again to see the menu items, then shift_click one.")]
    public string RightClick([Description("A ref from the latest snapshot.")] string @ref)
    {
        _host.Require().RightClick(@ref);
        return "menu-opened";
    }

    [McpServerTool(Name = "shift_type")]
    [Description("Set the value of / type text into the element by ref.")]
    public string Type(
        [Description("A ref from the latest snapshot.")] string @ref,
        [Description("Text to enter.")] string text)
    {
        _host.Require().Type(@ref, text);
        return "ok";
    }

    [McpServerTool(Name = "shift_read")]
    [Description("Read the text/value of the element by ref.")]
    public string? Read([Description("A ref from the latest snapshot.")] string @ref)
        => _host.Require().Read(@ref);

    [McpServerTool(Name = "shift_wait_for")]
    [Description("Poll until an element matching the given id/name/role is present, enabled and on-screen. Returns true if found before the timeout.")]
    public bool WaitFor(
        [Description("Author id to match — DOM 'id' (UIA AutomationId / AX identifier).")] string? id = null,
        [Description("Accessible name (aria-label / text) to match.")] string? name = null,
        [Description("Role to match, e.g. 'button', 'textbox'.")] string? role = null,
        [Description("Timeout in milliseconds (default 5000).")] int? timeoutMs = null)
        => _host.Require().WaitFor(new ElementSpec { Id = id, Name = name, Role = role }, timeoutMs);
}
