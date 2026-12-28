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

            // Directo a sus bloques: traerlo entero para repartirlo después ocuparía el doble.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 0, FileOptions.SequentialScan);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var head = Take<long>(file, hash, _headLength / sizeof(long));
            if (head[0] != _version)
            {
                return null;
            }

            var store = new NameStore();
            var count = checked((int)head[2]);
            store.Parents = Take<int>(file, hash, count);
            store.NameAt = Take<int>(file, hash, count + 1);
            store.FoldedAt = Take<int>(file, hash, count + 1);
            store.Lengths = Take<long>(file, hash, count);
            store.Times = Take<long>(file, hash, count);
            store.Kinds = Take<byte>(file, hash, count);
            store.Names = Take<byte>(file, hash, store.NameAt[count]);
            store.FoldedNames = Take<byte>(file, hash, store.FoldedAt[count]);
            var seal = new byte[SHA256.HashSizeInBytes];
            file.ReadExactly(seal);
            if (file.Position != file.Length || !hash.GetHashAndReset().AsSpan().SequenceEqual(seal))
            {
                return null;
            }

            store.Loaded(count);
            return new Saved(store, new DateTimeOffset(head[1], TimeSpan.Zero));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException or OverflowException or OutOfMemoryException)
        {
            return null;
        }
    }

    private static T[] Take<T>(FileStream file, IncrementalHash hash, int count) where T : unmanaged
    {
        // En uno roto, la cuenta puede ser cualquiera: no se pide memoria para más de lo que hay.
        if (count < 0 || (long)count * Marshal.SizeOf<T>() > file.Length - file.Position)
        {
            throw new EndOfStreamException();
        }

        var taken = GC.AllocateUninitializedArray<T>(count);
        var bytes = MemoryMarshal.AsBytes(taken.AsSpan());
        file.ReadExactly(bytes);
        hash.AppendData(bytes);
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
