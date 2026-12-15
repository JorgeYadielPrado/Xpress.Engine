using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy;

/// <summary>
/// Quitar tirando: lo contrario de una tirada. Con lo mismo que se tiraría (rutas y opciones), quita
/// de cada destino los ficheros que esa tirada habría dejado allí, solo si son el mismo fichero
/// (tamaño y fecha, la regla de <see cref="CopyOptions.IdenticalTolerance"/>). Lo distinto se deja.
/// </summary>
public sealed partial class CopyEngine
{
    /// <summary>
    /// Lo que quitaría de cada destino, sin tocar nada: para confirmar antes, porque borrar no se
    /// deshace. Recorre el origen y el destino: llamar fuera del hilo de la interfaz.
    /// </summary>
    public IReadOnlyList<RemovalPlan> PlanRemoval(IEnumerable<string> paths, IEnumerable<Target> from, CopyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var list = paths.ToList();
        var volumes = VolumeResolver.Snapshot();
        string VolumeFor(string path) => volumes.VolumeOf(path);
        var files = Planner.Expand(list, VolumeFor, FileFilter, Texts);
        return [.. from.Distinct().Select(target => PlanRemovalFor(target, files, options))];
    }

    private RemovalPlan PlanRemovalFor(Target target, List<SourceFile> files, CopyOptions options)
    {
        if (!target.Driver.Capabilities.FileSystem && target.Driver is not ITargetBrowser)
            return new RemovalPlan(target.Id, target.Root, [], [], 0, [], Texts.Format(MessageCode.DriverNoFileSystem, target.Root)) { RefusedCode = MessageCode.DriverNoFileSystem };
        if (!target.IsConnected || !target.RootExists)
            return new RemovalPlan(target.Id, target.Root, [], [], 0, [], Texts.Get(MessageCode.DeviceNotConnected)) { RefusedCode = MessageCode.DeviceNotConnected };
        var structure = StructureFor(options, target);
        var root = Path.GetFullPath(target.Root);
        // La carpeta donde cae la tirada (la del explorador, o la base de la estructura) no es de la
        // tirada: se queda aunque se vacíe. Solo se quitan las carpetas que la tirada habría creado.
        var kept = Path.Combine(structure.Base, structure.Mode == StructureMode.Inside ? structure.Folder! : "");
        var remove = new List<SyncFile>();
        var different = new List<SyncFile>();
        var folders = new HashSet<string>(Planner.PathComparer);
        var missing = 0;
        var relatives = new HashSet<string>(Planner.PathComparer);
        var planned = files.Select(f => (File: f, Relative: StructureResolver.Relative(f, structure, options.OnlyFiles))).ToList();
        // Tamaño y fecha de todo a la vez: en un teléfono, cada pregunta es un turno de espera.
        var stats = TreeOf(target).Stat([.. planned.Select(p => Path.GetFullPath(Path.Combine(root, p.Relative)))]);
        for (var i = 0; i < planned.Count; i++)
        {
            var (file, relative) = planned[i];
            relatives.Add(relative);
            if (stats[i] is not { } stat) { missing++; continue; }
            if (!Planner.IsIdentical(file, stat, options.IdenticalTolerance))
            {
                different.Add(new SyncFile(relative, stat.Length));
                continue;
            }
            remove.Add(new SyncFile(relative, stat.Length));
            for (var dir = Path.GetDirectoryName(relative); !string.IsNullOrEmpty(dir) && !Contains(dir, kept); dir = Path.GetDirectoryName(dir))
                folders.Add(dir);
        }
        // De la más honda hacia arriba: así una carpeta se vacía antes de mirar la que la contiene.
        var order = folders.OrderByDescending(Depth).ThenBy(d => d, Planner.PathComparer).ToList();
        return new RemovalPlan(target.Id, target.Root, remove, different, missing, order, null) { InWork = WorkAt(target, relatives) };
    }

    /// <summary>Lo de la lista de trabajo del destino en esas rutas, sea cual sea su estado.</summary>
    private List<long> WorkAt(Target target, HashSet<string> relatives)
    {
        List<long> ids = [];
        if (relatives.Count == 0) return ids;
        lock (Sync)
        {
            foreach (var t in _state.Transfers.Values)
                if (t.Target == target && !t.IsTerminal && !t.IsCancelled && relatives.Contains(RelativeOf(t))) ids.Add(t.Id);
            foreach (var f in target.Work.Failed)
                if (!_state.Transfers.ContainsKey(f.Id) && relatives.Contains(RelativeOf(f))) ids.Add(f.Id);
            foreach (var e in target.Work.NoRoom.All)
                if (relatives.Contains(e.Relative)) ids.Add(e.Id);
        }
        return ids;
    }

    /// <summary>
    /// Quitar tirando: primero sale de la lista de trabajo todo lo de esas rutas (lo que se copia se
    /// cancela y se espera a que suelte su parcial), después se borra del disco lo que es el mismo fichero.
    /// </summary>
    internal async Task<DeleteResult> RemoveDroppedAsync(Target target, RemovalPlan plan, IProgress<DeleteProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.InWork.Count > 0)
        {
            List<Task> ending;
            lock (Sync)
                ending = [.. plan.InWork.Select(id => _state.Transfers.GetValueOrDefault(id)).OfType<Transfer>()
                    .Where(t => t.Target == target && !t.IsTerminal).Select(t => t.Ended.Task)];
            RemoveFromWork(target, plan.InWork);
            await Task.WhenAll(ending).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        return await Task.Run(() => _explorer.RemoveDropped(target, plan, progress, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    /// <summary><paramref name="folder"/> es <paramref name="path"/> o la contiene.</summary>
    private static bool Contains(string folder, string path)
    {
        folder = Path.TrimEndingDirectorySeparator(folder);
        path = Path.TrimEndingDirectorySeparator(path);
        // «D:\» y «/» ya acaban en separador (Trim no se lo quita): no se les añade otro.
        var prefix = Path.EndsInDirectorySeparator(folder) ? folder[..^1] : folder;
        return Planner.PathComparer.Equals(folder, path)
            || path.StartsWith(prefix + Path.DirectorySeparatorChar, ExplorerPaths.PathCase)
            || path.StartsWith(prefix + Path.AltDirectorySeparatorChar, ExplorerPaths.PathCase);
    }

    private static int Depth(string relative) => relative.Count(c => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar);
}
