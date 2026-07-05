using System.Diagnostics;
using static Shift.Driver.Mac.MacNativeMethods;

namespace Shift.Driver.Mac;

/// <summary>
/// macOS backend: drives Shift through the Accessibility API (AXUIElement). Chromium projects both
/// native chrome and web content into the AX tree (that's how VoiceOver reads it), so a single walk
/// from the app element sees the same unified tree the Windows UIA backend does. Attaches to a
/// normally-launched Shift — no debug port — so it tests the real product.
///
/// <para>Requires the driving process to hold macOS Accessibility (TCC) permission:
/// System Settings → Privacy &amp; Security → Accessibility.</para>
/// </summary>
internal sealed class MacAxBackend : IShiftBackend
{
    private sealed class RegisteredAxElement
    {
        public required IntPtr Element { get; init; }   // CFRetained; released on registry clear
        public string? Id { get; init; }
        public string? Name { get; init; }
        public string? Role { get; init; }
    }

    private readonly Dictionary<string, RegisteredAxElement> _registry = new(StringComparer.Ordinal);
    private int _counter;

    private ShiftDriverOptions _options = new();
    private IntPtr _app;      // CFRetained application element
    private IntPtr _window;   // CFRetained window element

    public void Attach(ShiftDriverOptions options)
    {
        _options = options;

        if (!AXIsProcessTrusted())
        {
            throw new InvalidOperationException(
                "This process lacks macOS Accessibility permission. Grant it under " +
                "System Settings → Privacy & Security → Accessibility, then retry.");
        }

        foreach (var process in Process.GetProcesses())
        {
            string name;
            try { name = process.ProcessName; }
            catch { continue; }
            if (!name.Contains(options.ProcessNameContains, StringComparison.OrdinalIgnoreCase))
                continue;

            var app = AXUIElementCreateApplication(process.Id);
            if (app == IntPtr.Zero)
                continue;

            var window = PickWindow(app, options);
            if (window != IntPtr.Zero)
            {
                _app = app;
                _window = window;
                return;
            }
            CFRelease(app);
        }

        throw new InvalidOperationException(
            $"No Shift application window found for a process matching '{options.ProcessNameContains}'. Is Shift running?");
    }

    private static IntPtr PickWindow(IntPtr app, ShiftDriverOptions options)
    {
        var windows = GetElementArray(app, kAXWindowsAttribute);
        IntPtr chosen = IntPtr.Zero;
        foreach (var w in windows)
        {
            if (chosen != IntPtr.Zero)
            {
                CFRelease(w);
                continue;
            }
            if (!string.IsNullOrEmpty(options.WindowTitleContains))
            {
                var title = GetStringAttribute(w, kAXTitleAttribute) ?? "";
                if (!title.Contains(options.WindowTitleContains, StringComparison.OrdinalIgnoreCase))
                {
                    CFRelease(w);
                    continue;
                }
            }
            chosen = w; // keep this one retained
        }
        return chosen;
    }

    public SnapshotNode Snapshot()
    {
        ClearRegistry();
        // The window element is owned by the backend; Walk must not release it, so hand it a retained copy.
        return Walk(CFRetain(_window), 0) ?? new SnapshotNode { Backend = "ax", Role = "window" };
    }

    /// <summary>Walks the subtree. Takes ownership of <paramref name="element"/>: releases it unless it
    /// is registered (in which case the registry owns it).</summary>
    private SnapshotNode? Walk(IntPtr element, int depth)
    {
        if (depth > _options.MaxDepth)
        {
            CFRelease(element);
            return null;
        }

        var rawRole = GetStringAttribute(element, kAXRoleAttribute);
        var role = NormalizeRole(rawRole);
        var name = GetStringAttribute(element, kAXTitleAttribute)
                   ?? GetStringAttribute(element, kAXDescriptionAttribute);
        var id = GetStringAttribute(element, kAXIdentifierAttribute);
        var enabled = GetBoolAttribute(element, kAXEnabledAttribute) ?? true;

        var children = new List<SnapshotNode>();
        foreach (var child in GetElementArray(element, kAXChildrenAttribute))
        {
            if (Walk(child, depth + 1) is { } childNode)   // Walk takes ownership of child
                children.Add(childNode);
        }

        if (!IsInteresting(role, id))
        {
            CFRelease(element);
            if (children.Count == 0) return null;
            if (children.Count == 1) return children[0];
            return new SnapshotNode { Backend = "ax", Role = role, Children = children };
        }

        var @ref = Register(element, id, name, role); // registry now owns `element`
        return new SnapshotNode
        {
            Ref = @ref,
            Backend = "ax",
            Role = role,
            Name = string.IsNullOrWhiteSpace(name) ? null : name,
            Id = string.IsNullOrWhiteSpace(id) ? null : id,
            Enabled = enabled,
            Children = children.Count > 0 ? children : null,
        };
    }

    public void Click(string @ref) => WithElement(@ref, el => PerformAction(el, kAXPressAction));

    public void RightClick(string @ref)
    {
        WithElement(@ref, el => PerformAction(el, kAXShowMenuAction));
        WaitForMenu(_options.DefaultTimeoutMs);
    }

    public void Type(string @ref, string text) =>
        WithElement(@ref, el =>
        {
            if (SetStringValue(el, kAXValueAttribute, text))
                return true;
            // Fallback: focus and let the caller's keyboard automation take over is out of scope here;
            // report failure so the caller can re-snapshot / retry.
            return false;
        });

    public string? Read(string @ref)
    {
        string? result = null;
        WithElement(@ref, el =>
        {
            result = GetStringAttribute(el, kAXValueAttribute) ?? GetStringAttribute(el, kAXTitleAttribute);
            return true;
        });
        return result;
    }

    public bool WaitFor(ElementSpec spec, int? timeoutMs)
    {
        var deadline = Environment.TickCount64 + (timeoutMs ?? _options.DefaultTimeoutMs);
        do
        {
            var match = FindFirst(CFRetain(_window), spec, out var enabled);
            if (match != IntPtr.Zero)
            {
                CFRelease(match);
                if (enabled) return true;
            }
            Thread.Sleep(_options.PollIntervalMs);
        } while (Environment.TickCount64 < deadline);
        return false;
    }

    private bool WaitForMenu(int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        do
        {
            var menu = FindFirst(CFRetain(_app), new ElementSpec { Role = "menu" }, out _);
            if (menu != IntPtr.Zero)
            {
                CFRelease(menu);
                return true;
            }
            Thread.Sleep(_options.PollIntervalMs);
        } while (Environment.TickCount64 < deadline);
        return false;
    }

    /// <summary>DFS for the first element matching <paramref name="spec"/>. Takes ownership of
    /// <paramref name="root"/>; returns a retained match (caller releases) or Zero.</summary>
    private IntPtr FindFirst(IntPtr root, ElementSpec spec, out bool enabled)
    {
        enabled = false;
        var role = NormalizeRole(GetStringAttribute(root, kAXRoleAttribute));
        var name = GetStringAttribute(root, kAXTitleAttribute);
        var id = GetStringAttribute(root, kAXIdentifierAttribute);

        if (Matches(spec, id, name, role))
        {
            enabled = GetBoolAttribute(root, kAXEnabledAttribute) ?? true;
            return root; // transfer ownership to caller
        }

        foreach (var child in GetElementArray(root, kAXChildrenAttribute))
        {
            var hit = FindFirst(child, spec, out enabled);
            if (hit != IntPtr.Zero)
            {
                CFRelease(root);
                return hit;
            }
        }
        CFRelease(root);
        return IntPtr.Zero;
    }

    private static bool Matches(ElementSpec spec, string? id, string? name, string? role)
    {
        if (!string.IsNullOrEmpty(spec.Id) && !string.Equals(spec.Id, id, StringComparison.Ordinal)) return false;
        if (!string.IsNullOrEmpty(spec.Name) && !string.Equals(spec.Name, name, StringComparison.Ordinal)) return false;
        if (!string.IsNullOrEmpty(spec.Role) && !string.Equals(spec.Role, role, StringComparison.OrdinalIgnoreCase)) return false;
        return spec.Id != null || spec.Name != null || spec.Role != null;
    }

    private void WithElement(string @ref, Func<IntPtr, bool> action)
    {
        if (!_registry.TryGetValue(@ref, out var registered))
            throw new KeyNotFoundException($"Unknown ref '{@ref}'. Call Snapshot() to refresh refs.");

        if (action(registered.Element))
            return;

        // Action failed — the element may be gone. Re-find by identity and retry once.
        var spec = new ElementSpec { Id = registered.Id, Name = registered.Name, Role = registered.Role };
        var fresh = FindFirst(CFRetain(_window), spec, out _);
        if (fresh != IntPtr.Zero)
        {
            try { action(fresh); }
            finally { CFRelease(fresh); }
        }
    }

    private string Register(IntPtr element, string? id, string? name, string? role)
    {
        var @ref = "e" + (++_counter);
        _registry[@ref] = new RegisteredAxElement { Element = element, Id = id, Name = name, Role = role };
        return @ref;
    }

    private void ClearRegistry()
    {
        foreach (var entry in _registry.Values)
            CFRelease(entry.Element);
        _registry.Clear();
        _counter = 0;
    }

    private static bool IsInteresting(string role, string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
            return true;
        return role is "button" or "link" or "textbox" or "textarea" or "checkbox" or "radiobutton"
            or "popupbutton" or "combobox" or "menuitem" or "menu" or "menubutton" or "tab" or "tabgroup"
            or "list" or "row" or "cell" or "slider" or "document" or "window" or "image";
    }

    /// <summary>Normalize an AX role ("AXButton") to a lowercase name, mapping a few to shared terms.</summary>
    private static string NormalizeRole(string? axRole)
    {
        if (string.IsNullOrEmpty(axRole))
            return "unknown";
        var trimmed = axRole.StartsWith("AX", StringComparison.Ordinal) ? axRole[2..] : axRole;
        return trimmed.ToLowerInvariant() switch
        {
            "textfield" or "textarea" or "searchfield" => "textbox",
            "statictext" => "text",
            "webarea" => "document",
            "link" => "link",
            _ => trimmed.ToLowerInvariant(),
        };
    }

    public void Dispose()
    {
        ClearRegistry();
        if (_window != IntPtr.Zero) { CFRelease(_window); _window = IntPtr.Zero; }
        if (_app != IntPtr.Zero) { CFRelease(_app); _app = IntPtr.Zero; }
    }
}
