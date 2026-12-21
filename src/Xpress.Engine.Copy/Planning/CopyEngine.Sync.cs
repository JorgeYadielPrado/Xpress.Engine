using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy;

/// <summary>Sincronizar: lo que sobra en el destino se borra y lo movido se mueve, antes de copiar.</summary>
public sealed partial class CopyEngine
{
    private static SyncPlanner.Work SyncRefused(Target target, Reason reason) => SyncPlanner.Refuse(TreeOf(target), target.Root, reason);

    /// <summary>Cómo se recorre y se toca el destino: como carpeta, o por su driver.</summary>
    private static ITargetTree TreeOf(Target target) =>
        ExplorerPaths.BrowserOf(target) is { } browser ? new DriverTree(target.Root, target.Driver, browser) : FolderTree.Instance;

    /// <summary>Calcula y hace el borrado y el movido de un destino. Fuera del candado.</summary>
    private (SyncPlanner.Work Work, SyncDone Done) SyncTarget(Target target, IReadOnlyList<string> paths,
        IReadOnlyList<SourceFile> files, CopyOptions options, Func<string, string> volumeOf)
    {
        var work = ComputeSync(target, paths, files, options, volumeOf);
        if (work.Refused is not null) return (work, default);
        // La memoria del explorador sabe que esto lo borra o mueve el engine, no alguien de fuera.
        var index = _explorer.IndexOf(target);
        string Rel(string path) => TargetPaths.Relative(work.Root, path);
        var touched = work.Delete.Select(d => Rel(d.Path)).Concat(work.Move.SelectMany(m => new[] { Rel(m.From), Rel(m.To) })).ToList();
        foreach (var rel in touched) index?.Expect(rel);
        var (moved, deleted, failed) = SyncPlanner.Apply(work, Texts);
        if (index is not null)
        {
            foreach (var (path, _) in deleted ?? []) index.Removed(Rel(path));
            foreach (var (from, to, _) in moved ?? [])
            {
                index.Removed(Rel(from));
                index.MarkStale(Path.GetDirectoryName(Rel(to)) ?? "");
            }
            foreach (var rel in touched) index.Done(rel);
        }
        return (work, new SyncDone(moved, deleted, failed));
    }

    private SyncPlanner.Work ComputeSync(Target target, IReadOnlyList<string> paths, IReadOnlyList<SourceFile> files,
        CopyOptions options, Func<string, string> volumeOf)
    {
        string root;
        HashSet<string> busy;
        lock (Sync)
        {
            if (!target.IsConnected) return SyncRefused(target, Texts.Reason(ReasonCode.TargetNotConnected));
            root = target.Root;
            // Lo que otro trabajo está copiando ahí no se toca.
            busy = _state.ActiveDestinations.Keys.ToHashSet(DeviceNameComparer.Instance);
        }
        try
        {
            return SyncPlanner.Compute(TreeOf(target), paths, files, root, StructureFor(options, target), options, volumeOf,
                busy.Contains, Options.CopyEmptyFiles, Texts);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return SyncRefused(target, Texts.Reason(ReasonCode.TargetUnreadable, e.Message));
        }
    }

    private readonly record struct SyncDone(
        List<(string From, string To, long Length)>? Moved,
        List<(string Path, long Length)>? Deleted,
        List<(string Path, Reason Reason)>? Failed);

    /// <summary>Publica lo borrado y movido y lo anota. Devuelve los destinos ya puestos en su sitio. Bajo <see cref="Sync"/>.</summary>
    private HashSet<string> PublishSync(CopyJob job, Target target, SyncDone done)
    {
        var placed = new HashSet<string>(Planner.PathComparer);
        string Rel(string path) => TargetPaths.Relative(target.Root, path);
        foreach (var (from, to, length) in done.Moved ?? [])
        {
            placed.Add(to);
            // Lo movido sigue contando, con su ruta nueva.
            var oldRel = Rel(from);
            var newRel = Rel(to);
            target.Work.Deliveries.Move(oldRel, newRel);
            target.Work.Order.Move(oldRel, newRel);
            target.Work.FilesMoved++;
            _history.Device(target, HistoryEvent.Moved, newRel, oldRel, length);
            _hub.Publish(new FileMoved(job.Id, target.Id, oldRel, newRel, length));
        }
        foreach (var (path, length) in done.Deleted ?? [])
        {
            // Ya no está: deja de contar en el dispositivo.
            target.Work.Deliveries.Forget(Rel(path));
            target.Work.FilesDeleted++;
            _history.Device(target, HistoryEvent.Deleted, Rel(path), "", length);
            _hub.Publish(new FileDeleted(job.Id, target.Id, Rel(path), length));
        }
        if (done.Deleted is { Count: > 0 }) RoomMayHaveFreed(target);   // sitio nuevo: lo que no cabía quizá ya sí
        foreach (var (path, reason) in done.Failed ?? [])
        {
            job.PlanFailures++;
            _history.Device(target, HistoryEvent.Failed, Rel(path), "", 0, reason);
            _hub.Publish(new ItemFailed(job.Id, path, reason.Code, reason.Text));
        }
        return placed;
    }

    /// <summary>
    /// Lo que haría una tirada con <see cref="CopyOptions.Mode"/> en cada destino, sin tocar nada: qué
    /// se borraría, qué se movería y qué se copiaría. Para confirmar antes, porque borrar no se deshace.
    /// Recorre el origen y el destino: llamar fuera del hilo de la interfaz.
    /// </summary>
    public IReadOnlyList<SyncPlan> PlanSync(IEnumerable<string> paths, IEnumerable<Target> to, CopyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var list = paths.ToList();
        var volumes = VolumeResolver.Snapshot();
        string VolumeFor(string path) => volumes.VolumeOf(path);
        var targets = to.Distinct().ToList();
        List<SourceFile> files;
        try
        {
            files = Planner.Expand(list, VolumeFor, FileFilter, Texts, strict: options.Mode != CopyMode.Copy);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException and not FileNotFoundException)
        {
            // Lo mismo que hará la copia: el origen no se ve entero, no se borra nada.
            var why = Texts.Reason(ReasonCode.SourceIncomplete);
            return [.. targets.Select(t => new SyncPlan(t.Id, t.Root, [], [], [], [], why.Text) { RefusedCode = why.Code })];
        }
        return [.. targets.Select(target =>
        {
            if (options.Mode == CopyMode.Copy) return PlanCopy(target, files, options);
            var work = ComputeSync(target, list, files, options, VolumeFor);
            string Rel(string path) => TargetPaths.Relative(work.Root, path);
            var copy = work.Copy.Select(f => new SyncFile(StructureResolver.Relative(f, StructureFor(options, target), options.OnlyFiles), f.Length));
            return new SyncPlan(target.Id, work.Root, [.. work.Scopes.Select(Rel)],
                [.. work.Delete.Select(d => new SyncFile(Rel(d.Path), d.Length))],
                [.. work.Move.Select(m => new SyncMove(Rel(m.From), Rel(m.To), m.Length))],
                work.Refused is null ? [.. copy] : [], work.Refused?.Text) { RefusedCode = work.Refused?.Code };
        })];
    }

    /// <summary>
    /// Copiar (no borra ni mueve): lo que de verdad se copiaría, con las mismas reglas que la copia.
    /// Lo idéntico (con <see cref="CopyOptions.SkipIdentical"/>), lo vacío (sin
    /// <see cref="EngineOptions.CopyEmptyFiles"/>) y lo que otro trabajo ya escribe se quedan fuera.
    /// No tiene alcance: copiar nunca toca lo que ya hay, así que la raíz no se rechaza.
    /// </summary>
    private SyncPlan PlanCopy(Target target, IReadOnlyList<SourceFile> files, CopyOptions options)
    {
        string root;
        HashSet<string> busy;
        lock (Sync)
        {
            if (!target.IsConnected)
            {
                var reason = Texts.Reason(ReasonCode.TargetNotConnected);
                return new SyncPlan(target.Id, target.Root, [], [], [], [], reason.Text) { RefusedCode = reason.Code };
            }
            root = target.Root;
            busy = _state.ActiveDestinations.Keys.ToHashSet(Planner.PathComparer);
        }
        var structure = StructureFor(options, target);
        var wanted = files
            .Where(f => f.Length > 0 || Options.CopyEmptyFiles)
            .Select(f => (File: f, Rel: StructureResolver.Relative(f, structure, options.OnlyFiles)))
            .Select(x => (x.File, x.Rel, Full: TargetPaths.Combine(root, x.Rel)))
            .Where(x => !busy.Contains(x.Full))
            .ToList();
        try
        {
            var stats = options.SkipIdentical ? TreeOf(target).Stat([.. wanted.Select(x => x.Full)]) : null;
            var copy = new List<SyncFile>();
            for (var i = 0; i < wanted.Count; i++)
            {
                if (stats?[i] is { } there && Planner.IsIdentical(wanted[i].File, there, options.IdenticalTolerance)) continue;
                copy.Add(new SyncFile(wanted[i].Rel, wanted[i].File.Length));
            }
            return new SyncPlan(target.Id, root, [], [], [], copy, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            var reason = Texts.Reason(ReasonCode.TargetUnreadable, e.Message);
            return new SyncPlan(target.Id, root, [], [], [], [], reason.Text) { RefusedCode = reason.Code };
        }
    }
}
