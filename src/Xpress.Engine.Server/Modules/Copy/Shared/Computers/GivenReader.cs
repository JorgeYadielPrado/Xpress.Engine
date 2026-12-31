using System.Buffers;
using Xpress.Engine.Copy;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Computers;

/// <summary>Leer de este equipo lo que se le dio a otro. Solo lee.</summary>
internal static class GivenReader
{
    private const int _chunk = 1024 * 1024;

    public static GivenEntry? Look(string path) => Info(path) is { } info ? ToEntry(info, "") : null;

    /// <summary>Null si no existe.</summary>
    public static IReadOnlyList<GivenEntry>? List(string folder) => !Directory.Exists(folder) ? null
        : [.. new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }).Select(i => ToEntry(i, i.Name))];

    /// <summary>Como recorre el motor una carpeta que se le tira.</summary>
    public static FolderWalked Walk(string folder)
    {
        List<UnreadFolder> unread = [];
        if (!Directory.Exists(folder))
        {
            return new FolderWalked(null, unread);
        }

        var walk = new FolderWalk(new HiddenAndSystemFilter(), toSkip: 0, (path, why) =>
        {
            unread.Add(new UnreadFolder(GivenNames.Below(folder, path), why.Message));
            return true;
        });
        return new FolderWalked([.. walk.Files(folder).Select(f => new GivenEntry(GivenNames.Below(folder, f.Path), false, f.Length, f.LastWriteUtc))], unread);
    }

    /// <summary>Aunque otro lo tenga abierto para escribir: solo se mira.</summary>
    public static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0, FileOptions.SequentialScan | FileOptions.Asynchronous);

    /// <summary>
    /// Manda lo que queda del fichero. Contesta false, sin mandar el final, si cambió mientras se leía: quien lo recibe no puede darlo por bueno.
    /// </summary>
    public static async Task<bool> SendAsync(FileStream file, GivenEntry seen, Stream to, CancellationToken cancel)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(_chunk);
        try
        {
            for (var left = seen.Length - file.Position; left > 0;)
            {
                var got = await file.ReadAsync(buffer.AsMemory(0, (int)Math.Min(_chunk, left)), cancel);
                left -= got;
                if (got == 0 || (left == 0 && Look(file.Name) != seen))
                {
                    return false;
                }

                await to.WriteAsync(buffer.AsMemory(0, got), cancel);
            }

            return true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static FileSystemInfo? Info(string path) => Directory.Exists(path) ? new DirectoryInfo(path) : File.Exists(path) ? new FileInfo(path) : null;

    private static GivenEntry ToEntry(FileSystemInfo info, string name) => new(name, info is DirectoryInfo, info is FileInfo file ? file.Length : 0, FileDates.Of(info),
        (info.Attributes & Paths.Hidden) != 0, info.Attributes.HasFlag(FileAttributes.ReparsePoint));
}
