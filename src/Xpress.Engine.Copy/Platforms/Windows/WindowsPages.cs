using System.Runtime.InteropServices;

namespace Xpress.Engine.Copy.Platforms.Windows;

/// <summary><c>VirtualAlloc</c>/<c>VirtualFree</c>.</summary>
internal static class WindowsPages
{
    private const uint _commitReserve = 0x1000 | 0x2000;
    private const uint _release = 0x8000;
    private const uint _readWrite = 0x04;

    public static nint Take(int length) =>
        VirtualAlloc(0, (nuint)length, _commitReserve, _readWrite) is not 0 and var pages ? pages : throw new OutOfMemoryException();

    public static void Return(nint pages) => VirtualFree(pages, 0, _release);

    // DllImport y no LibraryImport: este pide una clase partial, y el motor no trocea clases.
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint VirtualAlloc(nint address, nuint size, uint allocationType, uint protection);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool VirtualFree(nint address, nuint size, uint freeType);
}
