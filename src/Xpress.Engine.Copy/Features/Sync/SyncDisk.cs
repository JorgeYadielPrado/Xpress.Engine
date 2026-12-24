using System.Collections.Concurrent;
using Xpress.Engine.Copy.Features.Planning;

namespace Xpress.Engine.Copy.Features.Sync;

/// <summary>Deja un destino como el origen: ve lo que hay en el alcance, y luego mueve y borra. Lo toca su aparato.</summary>
internal sealed class SyncDisk(IDevices devices)
{
    /// <summary>Los ficheros del alcance, sin los del motor.</summary>
    /// <param name="beat">Se llama a cada fichero: el aparato sigue contestando.</param>
    public List<PresentFile> List(SyncRequest request, Action beat)
    {
        var present = new Dictionary<string, PresentFile>(Paths.Comparer);
        foreach (var scope in request.Scopes)
        {
            foreach (var file in TreeOf(request).Files(DevicePath.Join(request.Root, scope), TreeLook.Visible))
            {
                beat();
                if (Paths.IsEngineFile(file.Path))
                {
                    continue;
                }

                var relative = DevicePath.Relative(request.Root, file.Path);
                present[relative] = new PresentFile(relative, file.Length, file.LastWriteUtc ?? default);
            }
        }
        return [.. present.Values];
    }

    /// <summary>Sabe cambiar un fichero de carpeta. Si no, se borra y se copia.</summary>
    public bool CanMove(SyncRequest request) => TreeOf(request).CanMove;

    /// <summary>Primero se mueve y luego se borra; al final, las carpetas que quedaron vacías dentro del alcance.</summary>
    public void Apply(SyncRequest request, IReadOnlyList<SyncFile> delete, IReadOnlyList<SyncMove> move, SyncProgress done, Action beat, CancellationToken stop)
    {
        var tree = TreeOf(request);
        string At(string relative) => DevicePath.Join(request.Root, relative);
        foreach (var m in move)
        {
            if (stop.IsCancellationRequested)
            {
                return;
            }

            if (Try(m.From, ReasonCode.MoveFailed, () => tree.Move(At(m.From), At(m.To))))
            {
                done.Moved.Enqueue(m);
            }
        }
        foreach (var d in delete)
        {
            if (stop.IsCancellationRequested)
            {
                return;
            }

            if (Try(d.Path, ReasonCode.DeleteFailed, () =>
            {
                if (!tree.DeleteFile(At(d.Path), evenReadOnly: true))
                {
                    throw new IOException(At(d.Path));
                }
            }))
            {
                done.Deleted.Enqueue(d);
            }
        }
        foreach (var scope in request.Scopes)
        {
            tree.DeleteEmptyInside(At(scope), beat, stop);
        }

        bool Try(string relative, ReasonCode code, Action change)
        {
            try
            {
                change();
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                done.Failed.Enqueue(new ScanFailure(At(relative), code, e.Message));
                return false;
            }
            finally
            {
                beat();
            }
        }
    }

    private IDeviceTree TreeOf(SyncRequest request) => devices.At(request.Root).Tree ?? throw new ReasonException(ReasonCode.TargetUnreadable);
}

/// <summary>Lo hecho hasta ahora en un destino: vale aunque el resto se abandone.</summary>
internal sealed class SyncProgress
{
    public ConcurrentQueue<SyncFile> Deleted { get; } = new();
    public ConcurrentQueue<SyncMove> Moved { get; } = new();
    public ConcurrentQueue<ScanFailure> Failed { get; } = new();
}
