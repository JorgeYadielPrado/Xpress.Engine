using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Planning;

namespace Xpress.Engine.Copy.Next.Features.Readers;

/// <summary>Lo que se encontró en otro disco, por la ruta del original.</summary>
internal sealed record SourceMatch(FolderPair Folders, IReadOnlyDictionary<string, SourceFile> Files);

/// <summary>
/// Busca en otro disco los mismos ficheros: mismo nombre, tamaño y fecha, en las mismas subcarpetas. Cada mirada al
/// disco tiene su plazo (<paramref name="limit"/>); lo que no contesta no está.
/// </summary>
internal sealed class SourceFinder(ProbeKit probes, IVolumes volumes, TimeSpan limit)
{
    /// <summary>Lo que una memoria FAT redondea la hora.</summary>
    private static readonly TimeSpan DateMargin = TimeSpan.FromSeconds(2);

    private const int AtOnce = 500;       // cada tanda tiene su plazo: miles en un disco lento no son un disco colgado
    private const int Depth = 4;          // hasta dónde se baja a buscar la carpeta
    private const int MostFolders = 5000;
    private const int Sample = 16;        // con ninguno de estos, una pareja de carpetas se descarta

    /// <summary>El disco de una carpeta. Null si no está o no contesta.</summary>
    public async Task<string?> DiskOfAsync(string folder) =>
        (await probes.TryAsync(() => Directory.Exists(folder) ? volumes.RootOf(folder) : null, limit).ConfigureAwait(false)).Value;

    /// <summary>
    /// Busca en <paramref name="folder"/>, o dentro de ella, la carpeta con lo mismo. Contesta la primera que lo tiene
    /// todo; si ninguna, la que más tiene.
    /// </summary>
    public async Task<SourceMatch> FindAsync(string volume, string disk, IReadOnlyList<WantedFile> files, string folder, bool ignoreDates = false)
    {
        var above = MatchRules.Above([.. files.Select(f => f.Path)], volume);
        var step = Math.Max(1, files.Count / Sample);
        List<WantedFile> sample = [.. files.Where((_, i) => i % step == 0)];
        var best = new SourceMatch(new FolderPair(above[0], folder), new Dictionary<string, SourceFile>());
        var inside = await FoldersInAsync(folder).ConfigureAwait(false);
        foreach (var some in MatchRules.Candidates(above, folder, inside).Distinct().Chunk(AtOnce))
        {
            var (_, likely) = await probes.TryAsync(() => some.Where(p => sample.Exists(f => Look(p, disk, f, ignoreDates) is not null)).ToList(), limit).ConfigureAwait(false);
            foreach (var pair in likely ?? [])
            {
                var found = await LookAsync(pair, disk, files, ignoreDates).ConfigureAwait(false);
                if (found.Count > best.Files.Count) best = new SourceMatch(pair, found);
                if (found.Count == files.Count) return best;
            }
        }
        return best;
    }

    /// <summary>De esos ficheros, los que están iguales al otro lado de la pareja.</summary>
    public async Task<IReadOnlyDictionary<string, SourceFile>> LookAsync(FolderPair folders, string disk, IReadOnlyList<WantedFile> files, bool ignoreDates = false)
    {
        var found = new Dictionary<string, SourceFile>(Paths.Comparer);
        foreach (var some in files.Chunk(AtOnce))
        {
            var (_, seen) = await probes.TryAsync(() => some.Select(f => (f.Path, There: Look(folders, disk, f, ignoreDates))).ToList(), limit).ConfigureAwait(false);
            if (seen is null) break;
            foreach (var (path, there) in seen) if (there is not null) found[path] = there;
        }
        return found;
    }

    private static SourceFile? Look(FolderPair folders, string disk, WantedFile file, bool ignoreDates)
    {
        if (folders.Map(file.Path) is not { } path) return null;
        try
        {
            var there = new FileInfo(path);
            if (!there.Exists || there.Length != file.Length) return null;
            if (!ignoreDates && file.LastWriteUtc is { } date && !Stamp.Of(there).IsSame(new Stamp(file.Length, date), DateMargin)) return null;
            return new SourceFile(there.FullName, there.Length, there.LastWriteTimeUtc, disk);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Las carpetas de dentro, por niveles y con un tope: no se recorre un disco entero.</summary>
    private async Task<IReadOnlyList<string>> FoldersInAsync(string folder)
    {
        var all = new List<string>();
        List<string> level = [folder];
        for (var depth = 0; depth < Depth && level.Count > 0 && all.Count < MostFolders; depth++)
        {
            var parents = level;
            (_, var next) = await probes.TryAsync(() => parents.SelectMany(Folders).Take(MostFolders - all.Count).ToList(), limit).ConfigureAwait(false);
            level = next ?? [];
            all.AddRange(level);
        }
        return all;
    }

    private static string[] Folders(string parent)
    {
        try { return Directory.GetDirectories(parent); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
