using System.Runtime.InteropServices;

namespace Xpress.Engine.Copy.Next.Platforms.MacOS;

/// <summary>macOS: una aserción de energía (se ve con <c>pmset -g assertions</c>).</summary>
internal sealed class MacKeepAwake : IDisposable
{
    private const uint Utf8 = 0x08000100;
    private const uint On = 255;

    private readonly uint _assertion;

    private MacKeepAwake(uint assertion) => _assertion = assertion;

    public static MacKeepAwake? Start(string reason)
    {
        var (type, name) = (CFStringCreateWithCString(0, "PreventUserIdleSystemSleep", Utf8), CFStringCreateWithCString(0, reason, Utf8));
        try
        {
            return IOPMAssertionCreateWithName(type, On, name, out var assertion) == 0 ? new MacKeepAwake(assertion) : null;
        }
        finally
        {
            CFRelease(type);
            CFRelease(name);
        }
    }

    public void Dispose() => _ = IOPMAssertionRelease(_assertion);

    // DllImport y no LibraryImport: este pide una clase partial, y el motor no trocea clases.
    [DllImport("/System/Library/Frameworks/IOKit.framework/IOKit")]
    private static extern int IOPMAssertionCreateWithName(nint type, uint level, nint name, out uint assertion);

    [DllImport("/System/Library/Frameworks/IOKit.framework/IOKit")]
    private static extern int IOPMAssertionRelease(uint assertion);

    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern nint CFStringCreateWithCString(nint allocator, [MarshalAs(UnmanagedType.LPUTF8Str)] string text, uint encoding);

    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern void CFRelease(nint reference);
}
