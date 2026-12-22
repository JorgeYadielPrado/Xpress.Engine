using System.Runtime.InteropServices;

namespace Xpress.Engine.Copy.Next.Platforms.Unix;

/// <summary><c>mmap</c>/<c>munmap</c>, en macOS y Linux.</summary>
internal static class UnixPages
{
    private const int ReadWrite = 0x1 | 0x2;
    private const int Private = 0x02;

    /// <param name="anonymous">El valor de <c>MAP_ANONYMOUS</c>, distinto en cada sistema.</param>
    public static nint Take(int length, int anonymous) =>
        mmap(0, (nuint)length, ReadWrite, Private | anonymous, -1, 0) is not -1 and var pages ? pages : throw new OutOfMemoryException();

    public static void Return(nint pages, int length) => _ = munmap(pages, (nuint)length);

    // DllImport y no LibraryImport: este pide una clase partial, y el motor no trocea clases.
    [DllImport("libc", SetLastError = true)]
    private static extern nint mmap(nint address, nuint length, int protection, int flags, int fd, long offset);

    [DllImport("libc", SetLastError = true)]
    private static extern int munmap(nint address, nuint length);
}
