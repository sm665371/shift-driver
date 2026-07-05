using System.Text.Json.Serialization;

namespace Shift.Driver;

/// <summary>
/// One node in the serialized accessibility snapshot handed to a caller (LLM or test). Callers
/// act on nodes by their <see cref="Ref"/>; they never touch the platform accessibility API
/// directly. The shape is identical across backends so callers are OS-agnostic.
/// </summary>
public sealed class SnapshotNode
{
    /// <summary>Stable handle for this element within the current snapshot (e.g. "e12"). Null for
    /// thin structural nodes that carry no identity and can't be acted on.</summary>
    [JsonPropertyName("ref")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Ref { get; set; }

    /// <summary>Which backend produced this node: "uia" (Windows) or "ax" (macOS).</summary>
    [JsonPropertyName("backend")]
    public string Backend { get; set; } = "";

    /// <summary>Accessibility role — normalized name (button, textbox, tab, menuitem, document, ...).</summary>
    [JsonPropertyName("role")]
    public string Role { get; set; } = "";

    /// <summary>Accessible name — sourced from aria-label / text / aria-labelledby for web nodes.</summary>
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    /// <summary>Stable author id — the DOM <c>id</c> attribute for web nodes (UIA AutomationId /
    /// AX identifier).</summary>
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("children")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<SnapshotNode>? Children { get; set; }
}
