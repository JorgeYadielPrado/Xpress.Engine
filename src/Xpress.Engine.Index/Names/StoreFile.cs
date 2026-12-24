using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Xpress.Engine.Index.Names;

/// <summary>
/// Guarda los nombres tal como están en memoria: guardar y cargar dos millones es cuestión de milisegundos. Al final lleva
/// su huella: uno a medias o roto se da por no guardado y se lee el disco otra vez.
/// </summary>
internal static class StoreFile
{
    private const int _version = 0x31495858;
    private const int _headLength = 3 * sizeof(long);

    /// <param name="ReadAt">Cuándo se leyó entero.</param>
    public sealed record Saved(NameStore Store, DateTimeOffset ReadAt);

    public static void Write(string path, NameStore store, DateTimeOffset readAt)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            List<ReadOnlyMemory<byte>> parts;
            lock (store.Sync)
            {
                parts = [.. Parts(store, readAt)];   // copiar lo que puede cambiar; el disco se espera fuera
            }

            foreach (var part in parts)
            {
                hash.AppendData(part.Span);
                file.Write(part.Span);
            }
            file.Write(hash.GetHashAndReset());
            file.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Lo guardado, o null si no hay o no vale.</summary>
    public static Saved? Read(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var all = File.ReadAllBytes(path);
            var data = all.AsSpan(0, all.Length - SHA256.HashSizeInBytes);
            if (!SHA256.HashData(data).AsSpan().SequenceEqual(all.AsSpan(data.Length)))
            {
                return null;
            }

            var head = MemoryMarshal.Cast<byte, long>(data[.._headLength]);
            if (head[0] != _version)
            {
                return null;
            }

            var rest = data[_headLength..];
            var store = new NameStore();
            var count = (int)head[2];
            store.Parents = Take<int>(ref rest, count);
            store.NameAt = Take<int>(ref rest, count + 1);
            store.FoldedAt = Take<int>(ref rest, count + 1);
            store.Lengths = Take<long>(ref rest, count);
            store.Times = Take<long>(ref rest, count);
            store.Kinds = Take<byte>(ref rest, count);
            store.Names = Take<byte>(ref rest, store.NameAt[count]);
            store.FoldedNames = Take<byte>(ref rest, store.FoldedAt[count]);
            store.Loaded(count);
            return new Saved(store, new DateTimeOffset(head[1], TimeSpan.Zero));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException or OverflowException or OutOfMemoryException)
        {
            return null;
        }
    }

    private static T[] Take<T>(ref Span<byte> rest, int count) where T : unmanaged
    {
        var size = count * Marshal.SizeOf<T>();
        var taken = MemoryMarshal.Cast<byte, T>(rest[..size]).ToArray();
        rest = rest[size..];
        return taken;
    }

    private static IEnumerable<ReadOnlyMemory<byte>> Parts(NameStore store, DateTimeOffset readAt)
    {
        var count = store.Count;
        yield return Bytes<long>([_version, readAt.UtcTicks, count], 3);
        yield return Bytes(store.Parents, count);
        yield return Bytes(store.NameAt, count + 1);
        yield return Bytes(store.FoldedAt, count + 1);
        yield return Bytes(store.Lengths, count);
        yield return Bytes(store.Times, count);
        yield return Bytes(store.Kinds, count);
        // Las letras no se copian: solo se añade detrás, y al crecer se pasa a otro bloque.
        yield return store.Names.AsMemory(0, store.NameAt[count]);
        yield return store.FoldedNames.AsMemory(0, store.FoldedAt[count]);
    }

    private static ReadOnlyMemory<byte> Bytes<T>(T[] array, int count) where T : unmanaged
    {
        var bytes = GC.AllocateUninitializedArray<byte>(count * Marshal.SizeOf<T>());
        MemoryMarshal.AsBytes(array.AsSpan(0, count)).CopyTo(bytes);
        return bytes;
    }
}
