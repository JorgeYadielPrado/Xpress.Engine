using System.IO.Enumeration;

namespace Xpress.Engine.Copy;

/// <summary>
/// Los ficheros de una carpeta y de todas las de dentro. Una que no se deja leer no detiene a las demás. Los enlaces se siguen, salvo el que
/// lleva a una carpeta en la que ya se está: saldría lo mismo una y otra vez.
/// </summary>
/// <param name="toSkip">Lo que no se mira, ni ficheros ni carpetas.</param>
/// <param name="unread">A quién se le dice la que no se pudo leer. Si contesta false, lanza.</param>
internal sealed class FolderWalk(IFileFilter? filter, FileAttributes toSkip, Func<string, Exception, bool> unread)
{
    private readonly EnumerationOptions _options = new() { IgnoreInaccessible = false, AttributesToSkip = toSkip };

    /// <param name="Behind">Dónde se estaba de verdad cada vez que se siguió un enlace para llegar aquí.</param>
    private sealed record Step(string Folder, IReadOnlyList<string> Behind);

    private readonly record struct Seen(string? Folder, bool IsLink, FoundFile File);

    public IEnumerable<FoundFile> Files(string folder)
    {
        var open = new Queue<Step>([new Step(folder, [])]);
        while (open.TryDequeue(out var step))
        {
            using var inside = Inside(step.Folder, isTop: step.Folder == folder);
            while (inside is not null && Next(inside, step.Folder))
            {
                var seen = inside.Current;
                if (seen.Folder is null)
                {
                    yield return seen.File;
                }
                else if (!seen.IsLink)
                {
                    open.Enqueue(step with { Folder = seen.Folder });
                }
                else if (Follow(seen.Folder, step) is { } linked)
                {
                    open.Enqueue(linked);
                }
            }
        }
    }

    private IEnumerator<Seen>? Inside(string folder, bool isTop)
    {
        try
        {
            return new FileSystemEnumerable<Seen>(folder, (ref entry) => entry.IsDirectory
                ? new Seen(entry.ToFullPath(), entry.Attributes.HasFlag(FileAttributes.ReparsePoint), default)
                : new Seen(null, false, Found((FileInfo)entry.ToFileSystemInfo())), _options)
            {
                ShouldIncludePredicate = (ref entry) => (entry.IsDirectory ? filter?.IncludeFolder(entry.ToFullPath(), entry.Attributes)
                    : filter?.IncludeFile(entry.ToFullPath(), entry.Attributes, entry.Length)) != false,
            }.GetEnumerator();
        }
        catch (DirectoryNotFoundException) when (!isTop)
        {
            return null;   // la borraron mientras se recorría
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && unread(folder, e))
        {
            return null;
        }
    }

    private bool Next(IEnumerator<Seen> inside, string folder)
    {
        try
        {
            return inside.MoveNext();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && unread(folder, e))
        {
            return false;
        }
    }

    /// <summary>Null: lleva a una carpeta en la que ya se está, o no se sabe a dónde.</summary>
    private Step? Follow(string link, Step from)
    {
        try
        {
            var (to, here) = (Real(link), Real(from.Folder));
            List<string> behind = [.. from.Behind, here];
            return behind.Exists(b => IsIn(to, b)) ? null : new Step(link, behind);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && unread(link, e))
        {
            return null;
        }
    }

    private static bool IsIn(string folder, string path) =>
        Paths.Comparer.Equals(folder, path) || path.StartsWith(Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar, Paths.Comparison);

    /// <summary>La misma carpeta, sin enlaces en su ruta.</summary>
    private static string Real(string path)
    {
        if (Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path)) is not { } above)
        {
            return path;
        }

        var here = Path.Combine(Real(above), Path.GetFileName(Path.TrimEndingDirectorySeparator(path)));
        return Directory.ResolveLinkTarget(here, returnFinalTarget: true) is { } target ? Real(target.FullName) : here;
    }

    private static FoundFile Found(FileInfo file) => new(file.FullName, file.Length, file.LastWriteTimeUtc);
}
