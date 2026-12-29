using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Xpress.Engine.Index.Names;
using Xpress.Engine.Index.Reading;

namespace Xpress.Engine.Index.Platforms.MacOS;

/// <summary><c>getattrlistbulk</c>: una carpeta entera con sus tamaños y fechas en pocas llamadas, en vez de preguntar fichero a fichero.</summary>
internal sealed unsafe partial class MacFolderReader : IFolderReader
{
    private const int _readOnlyFolder = 0x100000 | 0x1000000;   // O_DIRECTORY | O_CLOEXEC
    private const uint _name = 0x1, _objectType = 0x8, _modified = 0x400, _error = 0x20000000, _returned = 0x80000000;
    private const uint _dataLength = 0x200;
    private const uint _isFile = 1, _isFolder = 2;

    [ThreadStatic] private static byte[]? _buffer;

    public void Read(string folder, NameBatch found)
    {
        using var handle = Open(folder, _readOnlyFolder);
        if (handle.IsInvalid)
        {
            throw Failed(folder);
        }

        var wanted = new Attributes { Count = 5, Common = _returned | _error | _name | _objectType | _modified, File = _dataLength };
        var buffer = _buffer ??= new byte[256 * 1024];
        fixed (byte* start = buffer)
        {
            while (true)
            {
                var count = GetAttributes(handle, ref wanted, start, (nuint)buffer.Length, 0);
                if (count < 0)
                {
                    throw Failed(folder);
                }

                if (count == 0)
                {
                    return;
                }

                var entry = start;
                for (var i = 0; i < count; i++, entry += *(uint*)entry)
                {
                    Add(entry, found);
                }
            }
        }
    }

    /// <summary>Los datos vienen en el orden de sus bits, y el error, justo detrás de la lista de los que vienen.</summary>
    private static void Add(byte* entry, NameBatch found)
    {
        var (common, file) = (*(uint*)(entry + 4), *(uint*)(entry + 16));
        var at = entry + 24;
        if ((common & _error) != 0 || (common & _name) == 0)
        {
            return;
        }

        var name = new ReadOnlySpan<byte>(at + *(int*)at, (int)*(uint*)(at + 4) - 1);
        at += 8;
        uint type = 0;
        if ((common & _objectType) != 0)
        {
            type = *(uint*)at;
            at += 4;
        }
        long seconds = 0;
        if ((common & _modified) != 0)
        {
            seconds = *(long*)at;
            at += 16;
        }
        var length = (file & _dataLength) != 0 ? *(long*)at : 0;
        if (type is _isFile or _isFolder && !Skipped.IsName(name))
        {
            found.Add(name, type == _isFolder, length, Ticks(seconds));
        }
    }

    /// <summary>Una fecha imposible (la que deja un disco estropeado) vale la primera.</summary>
    private static long Ticks(long seconds) => seconds is < 0 or > 253_402_300_799 ? DateTime.UnixEpoch.Ticks : DateTime.UnixEpoch.Ticks + seconds * TimeSpan.TicksPerSecond;

    /// <summary>Con su errno, como los de .NET: dice si fue el disco.</summary>
    private static IOException Failed(string folder) => new($"{folder}: {Marshal.GetLastPInvokeErrorMessage()}", Marshal.GetLastPInvokeError());

    [StructLayout(LayoutKind.Sequential)]
    private struct Attributes
    {
        public ushort Count, Reserved;
        public uint Common, Volume, Folder, File, Fork;
    }

    [LibraryImport("libc", EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial SafeFileHandle Open(string path, int flags);

    [LibraryImport("libc", EntryPoint = "getattrlistbulk", SetLastError = true)]
    private static partial int GetAttributes(SafeFileHandle folder, ref Attributes wanted, byte* buffer, nuint size, ulong options);
}
