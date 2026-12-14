using System.Buffers;
using System.Runtime.InteropServices;

namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// Un búfer de bloque en memoria nativa (<see cref="BlockMemory.Native"/>): páginas pedidas al sistema
/// (<see cref="Pages"/>), fuera del heap del GC; no se mueve y se devuelve al sistema en el acto con
/// <see cref="Free"/>. Lo maneja solo <see cref="BlockPool"/>, que lo libera exactamente una vez.
/// </summary>
internal sealed unsafe class NativeBuffer : MemoryManager<byte>
{
    private byte* _pointer;
    private readonly int _length;

    public NativeBuffer(int length)
    {
        if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length));
        _length = length;
        _pointer = (byte*)Pages.Allocate((nuint)length);
    }

    public int Length => _length;

    public override Span<byte> GetSpan()
    {
        ObjectDisposedException.ThrowIf(_pointer is null, this);
        return new Span<byte>(_pointer, _length);
    }

    // La memoria nativa no se mueve: fijarla es dar el puntero.
    public override MemoryHandle Pin(int elementIndex = 0)
    {
        ObjectDisposedException.ThrowIf(_pointer is null, this);
        if ((uint)elementIndex > (uint)_length) throw new ArgumentOutOfRangeException(nameof(elementIndex));
        return new MemoryHandle(_pointer + elementIndex);
    }

    public override void Unpin() { }

    /// <summary>Devuelve la memoria al sistema. Lo llama el pool, una sola vez.</summary>
    public void Free()
    {
        var pointer = _pointer;
        if (pointer is null) throw Texts.Current.Error(m => new InvalidOperationException(m), MessageCode.BlockOverReleased);
        _pointer = null;
        Pages.Free(pointer, (nuint)_length);
    }

    // MemoryManager<T> es IDisposable; el dueño es el pool, que llama a Free.
    protected override void Dispose(bool disposing) { }
}

/// <summary>
/// Páginas pedidas directamente al sistema: <c>mmap</c>/<c>munmap</c> en macOS y Linux,
/// <c>VirtualAlloc</c>/<c>VirtualFree</c> en Windows. No pasan por <c>malloc</c>, que en macOS se
/// queda con lo liberado de hasta ~8 MB (medido: la huella no bajaba con los trozos de 7 MB). Así
/// liberar es devolver la RAM al sistema de verdad. En otro sistema, <see cref="NativeMemory"/>.
/// </summary>
internal static unsafe partial class Pages
{
    private const int ProtReadWrite = 0x1 | 0x2;
    private const int MapPrivate = 0x02;
    private static readonly int MapAnonymous = OperatingSystem.IsMacOS() ? 0x1000 : 0x20;
    private const uint MemCommitReserve = 0x1000 | 0x2000;
    private const uint MemRelease = 0x8000;
    private const uint PageReadWrite = 0x04;
    private const nuint Alignment = 4096;

    private static bool Mapped => OperatingSystem.IsMacOS() || OperatingSystem.IsLinux();

    public static void* Allocate(nuint length)
    {
        if (OperatingSystem.IsWindows())
        {
            var pages = VirtualAlloc(null, length, MemCommitReserve, PageReadWrite);
            return pages is not null ? pages : throw new OutOfMemoryException();
        }
        if (Mapped)
        {
            var pages = mmap(null, length, ProtReadWrite, MapPrivate | MapAnonymous, -1, 0);
            return pages != (void*)-1 ? pages : throw new OutOfMemoryException();
        }
        return NativeMemory.AlignedAlloc(length, Alignment);
    }

    public static void Free(void* pages, nuint length)
    {
        if (OperatingSystem.IsWindows()) VirtualFree(pages, 0, MemRelease);
        else if (Mapped) munmap(pages, length);
        else NativeMemory.AlignedFree(pages);
    }

    [LibraryImport("libc")]
    private static partial void* mmap(void* address, nuint length, int protection, int flags, int fd, long offset);

    [LibraryImport("libc")]
    private static partial int munmap(void* address, nuint length);

    [LibraryImport("kernel32.dll")]
    private static partial void* VirtualAlloc(void* address, nuint size, uint allocationType, uint protection);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool VirtualFree(void* address, nuint size, uint freeType);
}

/// <summary>Un búfer del pool: su memoria y, si es nativo, quien la libera.</summary>
internal readonly record struct BlockBuffer(Memory<byte> Memory, NativeBuffer? Native)
{
    public int Length => Memory.Length;
}
