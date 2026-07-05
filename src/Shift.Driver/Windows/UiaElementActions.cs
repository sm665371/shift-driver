using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;

namespace Shift.Driver.Windows;

/// <summary>Maps the façade verbs onto UIA control patterns, with sensible fallbacks.</summary>
internal static class UiaElementActions
{
    public static void Invoke(AutomationElement element)
    {
        if (element.Patterns.Invoke.PatternOrDefault is { } invoke)
        {
            invoke.Invoke();
            return;
        }
        if (element.Patterns.SelectionItem.PatternOrDefault is { } selectionItem)
        {
            selectionItem.Select();
            return;
        }
        if (element.Patterns.Toggle.PatternOrDefault is { } toggle)
        {
            toggle.Toggle();
            return;
        }
        if (element.Patterns.ExpandCollapse.PatternOrDefault is { } expandCollapse)
        {
            if (expandCollapse.ExpandCollapseState.ValueOrDefault == ExpandCollapseState.Collapsed)
                expandCollapse.Expand();
            else
                expandCollapse.Collapse();
            return;
        }
        // Last resort: synthesized mouse click at the element's center.
        element.Click();
    }

    public static void SetValue(AutomationElement element, string text)
    {
        if (element.Patterns.Value.PatternOrDefault is { } value && !value.IsReadOnly.ValueOrDefault)
        {
            value.SetValue(text);
            return;
        }
        element.Focus();
        Keyboard.Type(text);
    }

    public static string? ReadText(AutomationElement element)
    {
        if (element.Patterns.Value.PatternOrDefault is { } value)
            return value.Value.ValueOrDefault;
        return element.Properties.Name.ValueOrDefault;
    }
}
