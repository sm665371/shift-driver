using System.Diagnostics;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Conditions;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;

namespace Shift.Driver.Windows;

/// <summary>
/// Windows backend: an in-process UIA3 client (FlaUI). Uses a <see cref="CacheRequest"/> to batch
/// property reads across the subtree (the tax WinAppDriver hides), and scoped child walks instead
/// of whole-tree XPath serialization. Attaches to a normally-launched Shift window — no debug
/// port, no automation flags — so it tests the real product.
/// </summary>
internal sealed class WindowsUiaBackend : IShiftBackend
{
    private readonly UIA3Automation _automation = new();
    private readonly UiaRefRegistry _registry = new();
    private ShiftDriverOptions _options = new();
    private AutomationElement _window = null!;

    public void Attach(ShiftDriverOptions options)
    {
        _options = options;
        _window = FindShiftWindow()
            ?? throw new InvalidOperationException(
                $"No top-level window found for a process matching '{options.ProcessNameContains}'. Is Shift running?");
    }

    private AutomationElement? FindShiftWindow()
    {
        var windows = _automation.GetDesktop().FindAllChildren(cf => cf.ByControlType(ControlType.Window));
        AutomationElement? best = null;
        foreach (var w in windows)
        {
            int pid;
            try { pid = w.Properties.ProcessId.ValueOrDefault; }
            catch { continue; }

            string procName;
            try { procName = Process.GetProcessById(pid).ProcessName; }
            catch { continue; }

            if (!procName.Contains(_options.ProcessNameContains, StringComparison.OrdinalIgnoreCase))
                continue;

            var title = w.Properties.Name.ValueOrDefault ?? "";
            if (!string.IsNullOrEmpty(_options.WindowTitleContains) &&
                !title.Contains(_options.WindowTitleContains, StringComparison.OrdinalIgnoreCase))
                continue;

            // Prefer a titled window (the real browser frame) over chrome-less helper windows.
            if (best is null || !string.IsNullOrEmpty(title))
                best = w;
        }
        return best;
    }

    public SnapshotNode Snapshot()
    {
        _registry.Clear();

        // Batch Name/AutomationId/ControlType/IsOffscreen/IsEnabled for the whole subtree in one pass.
        var cache = new CacheRequest
        {
            AutomationElementMode = AutomationElementMode.Full,
            TreeScope = TreeScope.Subtree,
        };
        cache.Add(_automation.PropertyLibrary.Element.Name);
        cache.Add(_automation.PropertyLibrary.Element.AutomationId);
        cache.Add(_automation.PropertyLibrary.Element.ControlType);
        cache.Add(_automation.PropertyLibrary.Element.IsOffscreen);
        cache.Add(_automation.PropertyLibrary.Element.IsEnabled);

        using (cache.Activate())
        {
            return Walk(_window, 0) ?? new SnapshotNode { Backend = "uia", Role = "window" };
        }
    }

    private SnapshotNode? Walk(AutomationElement element, int depth)
    {
        if (depth > _options.MaxDepth)
            return null;

        var controlType = SafeControlType(element);
        var name = SafeGet(() => element.Properties.Name.ValueOrDefault, string.Empty);
        var automationId = SafeGet(() => element.Properties.AutomationId.ValueOrDefault, string.Empty);
        var offscreen = SafeGet(() => element.Properties.IsOffscreen.ValueOrDefault, false);
        var enabled = SafeGet(() => element.Properties.IsEnabled.ValueOrDefault, true);

        if (_options.PruneOffscreen && offscreen)
            return null;

        var children = new List<SnapshotNode>();
        foreach (var child in SafeChildren(element))
        {
            if (Walk(child, depth + 1) is { } childNode)
                children.Add(childNode);
        }

        var role = RoleName(controlType);

        if (!IsInteresting(controlType, automationId))
        {
            // Collapse identity-less structural wrappers so the tree stays shallow.
            if (children.Count == 0) return null;
            if (children.Count == 1) return children[0];
            return new SnapshotNode { Backend = "uia", Role = role, Children = children };
        }

        var @ref = _registry.Register(element, automationId, name, role);
        return new SnapshotNode
        {
            Ref = @ref,
            Backend = "uia",
            Role = role,
            Name = string.IsNullOrWhiteSpace(name) ? null : name,
            Id = string.IsNullOrWhiteSpace(automationId) ? null : automationId,
            Enabled = enabled,
            Children = children.Count > 0 ? children : null,
        };
    }

    public void Click(string @ref) => WithElement(@ref, UiaElementActions.Invoke);

    public void RightClick(string @ref)
    {
        WithElement(@ref, el => el.RightClick());
        WaitForMenu(_options.DefaultTimeoutMs);
    }

    public void Type(string @ref, string text) => WithElement(@ref, el => UiaElementActions.SetValue(el, text));

    public string? Read(string @ref)
    {
        string? result = null;
        WithElement(@ref, el => result = UiaElementActions.ReadText(el));
        return result;
    }

    public bool WaitFor(ElementSpec spec, int? timeoutMs)
    {
        var deadline = Environment.TickCount64 + (timeoutMs ?? _options.DefaultTimeoutMs);
        do
        {
            if (Find(spec) is { } found &&
                found.Properties.IsEnabled.ValueOrDefault &&
                !found.Properties.IsOffscreen.ValueOrDefault)
            {
                return true;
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
            // Native context menus open as a top-level Menu window under the desktop.
            if (_automation.GetDesktop().FindFirstChild(cf => cf.ByControlType(ControlType.Menu)) is not null)
                return true;
            Thread.Sleep(_options.PollIntervalMs);
        } while (Environment.TickCount64 < deadline);
        return false;
    }

    private void WithElement(string @ref, Action<AutomationElement> action)
    {
        if (!_registry.TryGet(@ref, out var registered))
            throw new KeyNotFoundException($"Unknown ref '{@ref}'. Call Snapshot() to refresh refs.");
        try
        {
            action(registered.Element);
        }
        catch when (Relocate(registered) is { } fresh)
        {
            // The captured handle went stale (tree shifted). Re-find by identity and retry once.
            action(fresh);
        }
    }

    private AutomationElement? Relocate(RegisteredUiaElement registered) =>
        Find(new ElementSpec { Id = registered.AutomationId, Name = registered.Name, Role = registered.Role });

    private AutomationElement? Find(ElementSpec spec) =>
        _window.FindFirstDescendant(cf => BuildCondition(cf, spec));

    private static ConditionBase BuildCondition(ConditionFactory cf, ElementSpec spec)
    {
        ConditionBase? condition = null;
        if (!string.IsNullOrEmpty(spec.Id))
            condition = cf.ByAutomationId(spec.Id);
        if (!string.IsNullOrEmpty(spec.Name))
            condition = condition is null ? cf.ByName(spec.Name) : condition.And(cf.ByName(spec.Name));
        if (!string.IsNullOrEmpty(spec.Role) && Enum.TryParse<ControlType>(spec.Role, ignoreCase: true, out var ct))
            condition = condition is null ? cf.ByControlType(ct) : condition.And(cf.ByControlType(ct));
        return condition ?? cf.ByControlType(ControlType.Window);
    }

    private static bool IsInteresting(ControlType type, string? automationId)
    {
        if (!string.IsNullOrWhiteSpace(automationId))
            return true;
        return type is ControlType.Button or ControlType.Hyperlink or ControlType.Edit
            or ControlType.CheckBox or ControlType.RadioButton or ControlType.ComboBox or ControlType.List
            or ControlType.ListItem or ControlType.MenuItem or ControlType.Menu or ControlType.Tab
            or ControlType.TabItem or ControlType.Slider or ControlType.TreeItem or ControlType.Document
            or ControlType.Window;
    }

    private static string RoleName(ControlType type) => type.ToString();

    private ControlType SafeControlType(AutomationElement element)
    {
        try { return element.Properties.ControlType.ValueOrDefault; }
        catch { return ControlType.Custom; }
    }

    // Cached UIA property reads can throw "Value does not fall within the expected range"
    // for elements the cache couldn't fully resolve; a single bad node must not sink the
    // whole snapshot walk. Mirror the defensive style of SafeControlType/SafeChildren.
    private static T SafeGet<T>(Func<T> read, T fallback)
    {
        try { return read(); }
        catch { return fallback; }
    }

    private static AutomationElement[] SafeChildren(AutomationElement element)
    {
        try { return element.FindAllChildren(); }
        catch { return Array.Empty<AutomationElement>(); }
    }

    public void Dispose() => _automation.Dispose();
}
