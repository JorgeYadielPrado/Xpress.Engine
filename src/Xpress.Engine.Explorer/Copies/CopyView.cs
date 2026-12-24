using Xpress.Engine.Copy;

namespace Xpress.Engine.Explorer.Copies;

/// <summary>Lo que va a una carpeta.</summary>
/// <param name="Folders">Las suyas en las que falta algo, a cualquier profundidad.</param>
internal sealed record CopiesIn(IReadOnlyList<CopyAt> Files, IReadOnlyList<CopiesInside> Folders)
{
    public static CopiesIn None { get; } = new([], []);

    /// <summary>Algo va a llegar: la carpeta se puede abrir aunque aún no exista.</summary>
    public bool IsComing => Files.Any(f => f.IsLive) || Folders.Any(f => f.Pending > 0);
}

/// <summary>Un fichero que se copia, se copió o falló.</summary>
internal sealed record CopyAt(string Path, long Length, EntryState State, double Progress = 0)
{
    /// <summary>Aún va hacia ahí: se copia o espera turno.</summary>
    public bool IsLive => State is EntryState.Copying or EntryState.Queued;
}

/// <summary>Lo que falta dentro de una carpeta.</summary>
internal sealed record CopiesInside(string Name, int Pending, int Failed);

/// <summary>
/// Lo que el motor está copiando, por ruta: se ve en cualquier carpeta que sea de un destino, la abra quien la abra. Sin nada que
/// copiar, no dice nada.
/// </summary>
internal sealed class CopyView(CopyEngine engine)
{
    /// <summary>Lo que va a una carpeta. Vale también una que contiene destinos: lo suyo cuenta en la que lleva a ellos.</summary>
    public async Task<CopiesIn> InAsync(string folder)
    {
        List<CopyAt> files = [];
        List<CopiesInside> folders = [];
        foreach (var seen in await ConnectedAsync().ConfigureAwait(false))
        {
            var target = engine.Target(seen.Id);
            if (FilePath.IsIn(seen.Root, folder))
            {
                var work = await target.WorkInAsync(FilePath.Below(seen.Root, folder)).ConfigureAwait(false);
                files.AddRange(ToCopies(seen, work.Files));
                folders.AddRange(work.Folders.Select(f => new CopiesInside(f.Name, f.Pending, f.Failed)));
            }
            else if (FilePath.IsIn(folder, seen.Root))
            {
                var work = await target.WorkInAsync("").ConfigureAwait(false);
                var here = ToCopies(seen, work.Files).ToList();
                folders.Add(new CopiesInside(FilePath.FirstBelow(folder, seen.Root),
                    here.Count(f => f.IsLive) + work.Folders.Sum(f => f.Pending), here.Count(f => f.State == EntryState.Failed) + work.Folders.Sum(f => f.Failed)));
            }
        }
        return files.Count + folders.Count == 0 ? CopiesIn.None : new CopiesIn(files, Together(folders));
    }

    /// <summary>Lo que va a una carpeta y a las de dentro, fichero a fichero.</summary>
    public async Task<IReadOnlyList<CopyAt>> UnderAsync(string folder)
    {
        List<CopyAt> files = [];
        foreach (var seen in await ConnectedAsync().ConfigureAwait(false))
        {
            if (!FilePath.IsIn(seen.Root, folder) && !FilePath.IsIn(folder, seen.Root))
            {
                continue;
            }

            var work = await engine.Target(seen.Id).WorkAsync().ConfigureAwait(false);
            files.AddRange(ToCopies(seen, work).Where(f => FilePath.IsIn(folder, f.Path)));
        }
        return files;
    }

    /// <summary>Las raíces de los destinos en los que se está escribiendo ahora.</summary>
    public async Task<IReadOnlyList<string>> WritingAsync() => [.. (await ConnectedAsync().ConfigureAwait(false)).Where(t => t.Running.Count > 0).Select(t => t.Root)];

    private async Task<IEnumerable<TargetSnapshot>> ConnectedAsync() => (await engine.SnapshotAsync().ConfigureAwait(false)).Targets.Where(t => t.IsConnected);

    /// <summary>Dos destinos pueden estar en la misma carpeta.</summary>
    private static List<CopiesInside> Together(List<CopiesInside> folders) =>
        [.. folders.GroupBy(f => f.Name, Paths.Comparer).Select(g => new CopiesInside(g.Key, g.Sum(f => f.Pending), g.Sum(f => f.Failed))).Where(f => f.Pending + f.Failed > 0)];

    private static IEnumerable<CopyAt> ToCopies(TargetSnapshot target, IReadOnlyList<WorkItem> work)
    {
        var running = target.Running.ToDictionary(r => r.Id);
        foreach (var item in work)
        {
            if (StateOf(item.State) is not { } state)
            {
                continue;
            }

            var progress = running.TryGetValue(item.Id, out var r) && r.Length > 0 ? Math.Clamp((double)r.Written / r.Length, 0, 1) : 0;
            yield return new CopyAt(FilePath.Join(target.Root, item.Path), item.Length, state, progress);
        }
    }

    /// <summary>Lo que no cabe no va hacia ahí: espera en su propia lista.</summary>
    private static EntryState? StateOf(WorkState state) => state switch
    {
        WorkState.Queued => EntryState.Queued,
        WorkState.Copying => EntryState.Copying,
        WorkState.Done => EntryState.Delivered,
        WorkState.Failed => EntryState.Failed,
        _ => null,
    };
}
