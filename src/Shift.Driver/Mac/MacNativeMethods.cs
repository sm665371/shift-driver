using System.Runtime.InteropServices;
using System.Text;

namespace Shift.Driver.Mac;

/// <summary>
/// P/Invoke into macOS CoreFoundation + the Accessibility API (HIServices, part of
/// ApplicationServices), plus small managed helpers. AXUIElement refs are CoreFoundation objects:
/// values returned by the Copy* calls are +1 retained and must be released by the caller.
/// </summary>
internal static partial class MacNativeMethods
{
    private const string CoreFoundation =
        "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string ApplicationServices =
        "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";

    private const uint kCFStringEncodingUTF8 = 0x08000100;

    /// <summary>AXError.Success</summary>
    public const int AXSuccess = 0;

    // ---- Accessibility attribute / action names ----
    public const string kAXRoleAttribute = "AXRole";
    public const string kAXTitleAttribute = "AXTitle";
    public const string kAXDescriptionAttribute = "AXDescription";
    public const string kAXValueAttribute = "AXValue";
    public const string kAXChildrenAttribute = "AXChildren";
    public const string kAXWindowsAttribute = "AXWindows";
    public const string kAXEnabledAttribute = "AXEnabled";
    public const string kAXIdentifierAttribute = "AXIdentifier";
    public const string kAXFocusedAttribute = "AXFocused";
    public const string kAXPressAction = "AXPress";
    public const string kAXShowMenuAction = "AXShowMenu";

    // ---- CoreFoundation ----
    [LibraryImport(CoreFoundation)]
    public static partial void CFRelease(IntPtr cf);

    [LibraryImport(CoreFoundation)]
    public static partial IntPtr CFRetain(IntPtr cf);

    [LibraryImport(CoreFoundation)]
    public static partial ulong CFGetTypeID(IntPtr cf);

    [LibraryImport(CoreFoundation)]
    public static partial ulong CFStringGetTypeID();

    [LibraryImport(CoreFoundation)]
    public static partial ulong CFArrayGetTypeID();

    [LibraryImport(CoreFoundation)]
    public static partial ulong CFBooleanGetTypeID();

    [LibraryImport(CoreFoundation)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool CFBooleanGetValue(IntPtr boolean);

    [LibraryImport(CoreFoundation)]
    public static partial long CFArrayGetCount(IntPtr array);

    [LibraryImport(CoreFoundation)]
    public static partial IntPtr CFArrayGetValueAtIndex(IntPtr array, long index);

    [LibraryImport(CoreFoundation, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr CFStringCreateWithCString(IntPtr alloc, string cStr, uint encoding);

    [LibraryImport(CoreFoundation)]
    public static partial long CFStringGetLength(IntPtr str);

    [LibraryImport(CoreFoundation)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool CFStringGetCString(IntPtr str, byte[] buffer, long bufferSize, uint encoding);

    // ---- Accessibility (HIServices) ----
    [LibraryImport(ApplicationServices)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool AXIsProcessTrusted();

    [LibraryImport(ApplicationServices)]
    public static partial ulong AXUIElementGetTypeID();

    [LibraryImport(ApplicationServices)]
    public static partial IntPtr AXUIElementCreateApplication(int pid);

    [LibraryImport(ApplicationServices)]
    public static partial int AXUIElementCopyAttributeValue(IntPtr element, IntPtr attribute, out IntPtr value);

    [LibraryImport(ApplicationServices)]
    public static partial int AXUIElementSetAttributeValue(IntPtr element, IntPtr attribute, IntPtr value);

    [LibraryImport(ApplicationServices)]
    public static partial int AXUIElementPerformAction(IntPtr element, IntPtr action);

    // ---- Managed helpers ----

    /// <summary>Create a CFString (caller must CFRelease). Cached per attribute name below.</summary>
    public static IntPtr NewCFString(string value) =>
        CFStringCreateWithCString(IntPtr.Zero, value, kCFStringEncodingUTF8);

    public static string? CFStringToManaged(IntPtr cfStr)
    {
        if (cfStr == IntPtr.Zero) return null;
        var len = CFStringGetLength(cfStr);
        var max = (len * 4) + 1;
        var buffer = new byte[max];
        if (!CFStringGetCString(cfStr, buffer, max, kCFStringEncodingUTF8))
            return null;
        var end = Array.IndexOf(buffer, (byte)0);
        if (end < 0) end = buffer.Length;
        return Encoding.UTF8.GetString(buffer, 0, end);
    }

    /// <summary>Interned CFString for an attribute/action name (lives for process lifetime).</summary>
    private static readonly Dictionary<string, IntPtr> AttrCache = new(StringComparer.Ordinal);

    public static IntPtr Attr(string name)
    {
        if (!AttrCache.TryGetValue(name, out var cf))
        {
            cf = NewCFString(name);
            AttrCache[name] = cf;
        }
        return cf;
    }

    /// <summary>Read a string-valued attribute. Returns null if absent or not a string.</summary>
    public static string? GetStringAttribute(IntPtr element, string attribute)
    {
        if (AXUIElementCopyAttributeValue(element, Attr(attribute), out var value) != AXSuccess || value == IntPtr.Zero)
            return null;
        try
        {
            return CFGetTypeID(value) == CFStringGetTypeID() ? CFStringToManaged(value) : null;
        }
        finally
        {
            CFRelease(value);
        }
    }

    /// <summary>Read a boolean-valued attribute (e.g. AXEnabled). Returns null if absent.</summary>
    public static bool? GetBoolAttribute(IntPtr element, string attribute)
    {
        if (AXUIElementCopyAttributeValue(element, Attr(attribute), out var value) != AXSuccess || value == IntPtr.Zero)
            return null;
        try
        {
            return CFGetTypeID(value) == CFBooleanGetTypeID() ? CFBooleanGetValue(value) : null;
        }
        finally
        {
            CFRelease(value);
        }
    }

    /// <summary>Read an element-array attribute (AXChildren / AXWindows), CFRetaining each element so
    /// it outlives the array. Caller owns the returned refs and must CFRelease them.</summary>
    public static List<IntPtr> GetElementArray(IntPtr element, string attribute)
    {
        var result = new List<IntPtr>();
        if (AXUIElementCopyAttributeValue(element, Attr(attribute), out var array) != AXSuccess || array == IntPtr.Zero)
            return result;
        try
        {
            if (CFGetTypeID(array) != CFArrayGetTypeID())
                return result;
            var count = CFArrayGetCount(array);
            for (long i = 0; i < count; i++)
            {
                var child = CFArrayGetValueAtIndex(array, i);
                if (child != IntPtr.Zero)
                    result.Add(CFRetain(child));
            }
        }
        finally
        {
            CFRelease(array);
        }
        return result;
    }

    public static bool PerformAction(IntPtr element, string action) =>
        AXUIElementPerformAction(element, Attr(action)) == AXSuccess;

    public static bool SetStringValue(IntPtr element, string attribute, string value)
    {
        var cf = NewCFString(value);
        try
        {
            return AXUIElementSetAttributeValue(element, Attr(attribute), cf) == AXSuccess;
        }
        finally
        {
            CFRelease(cf);
        }
    }
}
