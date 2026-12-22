using System.Collections.Concurrent;
using Xpress.Engine.Copy.Next.Features.Planning;
using Xpress.Engine.Copy.Next.Platforms;

namespace Xpress.Engine.Copy.Next.Features.Sync;

/// <summary>El disco de un destino, para dejarlo como el origen: recorrer el alcance, mover y borrar.</summary>
internal static class SyncDisk
{
    // Ocultos y de sistema: no se copian de aquí, no se borran. Enlaces: ni se siguen (saldrían del alcance) ni
    // se borran.
    private static readonly EnumerationOptions Visible = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
    };

    /// <summary>Los ficheros del alcance, sin los del motor.</summary>
    /// <param name="beat">Se llama a cada fichero: el disco sigue contestando.</param>
    public static List<PresentFile> List(SyncRequest request, Action beat)
    {
        var present = new Dictionary<string, PresentFile>(Paths.Comparer);
        foreach (var folder in request.Scopes.Select(s => new DirectoryInfo(Path.Combine(request.Root, s))))
        {
            if (!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            foreach (var file in folder.EnumerateFiles("*", Visible))
            {
                beat();
                if (Paths.IsEngineFile(file.FullName)) continue;
                var relative = Path.GetRelativePath(request.Root, file.FullName);
                present[relative] = new PresentFile(relative, file.Length, file.LastWriteTimeUtc);
            }
        }
        return [.. present.Values];
    }

    /// <summary>Primero se mueve y luego se borra; al final, las carpetas que quedaron vacías dentro del alcance.</summary>
    public static void Apply(SyncRequest request, IReadOnlyList<SyncFile> delete, IReadOnlyList<SyncMove> move, SyncProgress done, Action beat, CancellationToken stop)
    {
        foreach (var m in move)
        {
            if (stop.IsCancellationRequested) return;
            var to = Path.Combine(request.Root, m.To);
            if (Try(m.From, ReasonCode.MoveFailed, () =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Move(Path.Combine(request.Root, m.From), to, overwrite: false);
            })) done.Moved.Enqueue(m);
        }
        foreach (var d in delete)
        {
            if (stop.IsCancellationRequested) return;
            if (Try(d.Path, ReasonCode.DeleteFailed, () =>
            {
                var file = new FileInfo(Path.Combine(request.Root, d.Path));
                if (file is { Exists: true, IsReadOnly: true }) file.IsReadOnly = false;
                if (!Platform.Current.DeleteFile(file.FullName)) throw new IOException(file.FullName);
            })) done.Deleted.Enqueue(d);
        }
        foreach (var scope in request.Scopes) RemoveEmptyFolders(Path.Combine(request.Root, scope), beat, stop);

        bool Try(string relative, ReasonCode code, Action change)
        {
            try
            {
                change();
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                done.Failed.Enqueue(new ScanFailure(Path.Combine(request.Root, relative), code, e.Message));
                return false;
            }
            finally
            {
                beat();
            }
        }
    }

    private static void RemoveEmptyFolders(string scope, Action beat, CancellationToken stop)
    {
        var top = new DirectoryInfo(scope);
        if (!top.Exists || top.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
        try
        {
            // De las más hondas a las de arriba; el alcance se queda.
            foreach (var folder in top.EnumerateDirectories("*", Visible).OrderByDescending(d => d.FullName.Length).ToList())
            {
                if (stop.IsCancellationRequested) return;
                beat();
                try
                {
                    if (!folder.EnumerateFileSystemInfos().Any()) Platform.Current.DeleteEmptyFolder(folder.FullName);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    System.Diagnostics.Trace.TraceWarning(e.Message);   // se queda: una carpeta vacía no es un fallo
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(e.Message);
        }
    }
}

/// <summary>Lo hecho hasta ahora en un destino: vale aunque el resto se abandone.</summary>
internal sealed class SyncProgress
{
    public ConcurrentQueue<SyncFile> Deleted { get; } = new();
    public ConcurrentQueue<SyncMove> Moved { get; } = new();
    public ConcurrentQueue<ScanFailure> Failed { get; } = new();
}
