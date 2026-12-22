using System.Runtime.InteropServices;

namespace Xpress.Engine.Copy.Next.Platforms.Windows;

/// <summary><c>VirtualAlloc</c>/<c>VirtualFree</c>.</summary>
internal static class WindowsPages
{
    private const uint CommitReserve = 0x1000 | 0x2000;
    private const uint Release = 0x8000;
    private const uint ReadWrite = 0x04;

    public static nint Take(int length) =>
        VirtualAlloc(0, (nuint)length, CommitReserve, ReadWrite) is not 0 and var pages ? pages : throw new OutOfMemoryException();

    public static void Return(nint pages) => VirtualFree(pages, 0, Release);

    // DllImport y no LibraryImport: este pide una clase partial, y el motor no trocea clases.
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint VirtualAlloc(nint address, nuint size, uint allocationType, uint protection);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool VirtualFree(nint address, nuint size, uint freeType);
}
