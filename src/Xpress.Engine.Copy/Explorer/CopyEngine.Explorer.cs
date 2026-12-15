using Xpress.Engine.Copy.Internal;
using static Xpress.Engine.Copy.Internal.ExplorerPaths;

namespace Xpress.Engine.Copy;

/// <summary>
/// Lo que el explorador (<see cref="ExplorerService"/>) pide al núcleo: qué se está copiando, qué
/// falló o se entregó, y qué cambia en las cuentas cuando se borra o renombra algo.
/// </summary>
public sealed partial class CopyEngine : IExplorerHost
{
    /// <summary>El explorador de los destinos.</summary>
    internal ExplorerService Explorer => _explorer;

    IReadOnlyList<Target> IExplorerHost.TargetsSnapshot()
    {
        lock (Sync) return [.. _state.Targets];
    }

    bool IExplorerHost.IsRegistered(Target target)
    {
        lock (Sync) return _state.Targets.Contains(target);
    }

    ExplorerView IExplorerHost.ViewUnder(Target target, string prefix)
    {
        lock (Sync)
        {
            List<LiveEntry> live = [.. _state.Transfers.Values
                .Where(t => t.Target == target && !t.IsTerminal && t.DestinationPath.StartsWith(prefix, PathCase))
                .Select(t => new LiveEntry(t.DestinationPath,
                    t.Writing ? EntryState.Copying : EntryState.Queued,
                    t.Writing && t.File.Length > 0 ? Math.Clamp((double)t.BytesWritten / t.File.Length, 0, 1) : 0,
                    t.File.Length))];
            var failed = target.Work.Failed.Where(t => t.DestinationPath.StartsWith(prefix, PathCase))
                .Select(t => t.DestinationPath).ToHashSet(Planner.PathComparer);
            var delivered = target.Work.Deliveries.Paths.ToHashSet(Planner.PathComparer);
            return new ExplorerView(live, failed, delivered);
        }
    }

    bool IExplorerHost.IsBusy(Target target, string full)
    {
        lock (Sync) return IsBusy(target, full);
    }

    bool IExplorerHost.IsDeleting(Target target)
    {
        lock (Sync) return target.Work.DeletesRunning > 0;
    }

    bool IExplorerHost.IsWriting(Target target)
    {
        lock (Sync) return _state.Transfers.Values.Any(t => t.Target == target && t.Writing);
    }

    bool IExplorerHost.HasLiveAt(Target target, string full)
    {
        // Sin el candado del núcleo: lo pregunta el índice con el suyo cogido, y el núcleo coge el del
        // índice al entregar (Deliver → FileWritten). Cogerlo aquí colgaba el destino a veces (borrar
        // mientras se copia: el índice releía la carpeta justo cuando terminaba un fichero).
        var active = _state.ActiveDestinations;
        if (active.TryGetValue(full, out var exact) && exact.Target == target) return true;
        var inside = WithSeparator(full);
        foreach (var (path, t) in active)
            if (t.Target == target && path.StartsWith(inside, PathCase)) return true;
        return false;
    }

    /// <summary>
    /// Ejecuta un borrado en el destino: se niega sin hacer nada si algo de <paramref name="items"/> se
    /// está copiando o espera turno. Mientras dura, el planificador no decide nada para este destino: si
    /// no, podría omitir un fichero «idéntico» que se borra justo después, o el borrado quitaría una copia nueva.
    /// </summary>
    T IExplorerHost.WhileDeleting<T>(Target target, IReadOnlyList<string> items, Func<T> work)
    {
        lock (Sync)
        {
            foreach (var full in items)
                if (IsBusy(target, full)) throw Texts.Error(m => new InvalidOperationException(m), MessageCode.BeingCopied, Path.GetFileName(full));
            target.Work.DeletesRunning++;
            target.Work.DeletesDone ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        // Mientras se borra, el destino no escribe (fuera del candado: cerrar la puerta despierta a otros).
        // Lo que estaba a mitad termina su trozo y espera; el borrado espera a eso, con plazo: una escritura
        // colgada no lo retiene más que el plazo de E/S.
        target.PauseState.DeleteStarted();
        try
        {
            // Un teléfono termina su fichero (y el borrado espera su turno en el teléfono): no se espera aquí.
            if (target.PauseState.DeleteStopsWrites) target.Work.WaitWritesIdle(Guard.Limit, _shutdown.Token);
            return work();
        }
        finally
        {
            if (target.PauseState.DeleteEnded()) Kick();   // vuelve a escribir donde lo dejó
            TaskCompletionSource? done = null;
            lock (Sync)
            {
                // Borrar deja sitio: el libre se pregunta otra vez en cuanto esté quieto.
                target.Work.FreeStale = true;
                if (--target.Work.DeletesRunning == 0)
                {
                    done = target.Work.DeletesDone;
                    target.Work.DeletesDone = null;
                }
            }
            done?.TrySetResult();   // fuera del candado
            RoomMayHaveFreed(target);   // borrar deja sitio: lo que no cabía quizá ya sí
        }
    }

    void IExplorerHost.Deleted(Target target, IReadOnlyList<(string Rel, long Length)> deleted)
    {
        lock (Sync)
            foreach (var (rel, length) in deleted)
            {
                target.Work.Deliveries.Forget(rel);
                _history.Device(target, HistoryEvent.Deleted, rel, "", length);
                _hub.Publish(new FileDeleted(0, target.Id, rel, length));
            }
    }

    void IExplorerHost.Missing(Target target, IReadOnlyList<string> rels)
    {
        if (ForgetDelivered(target, rels, ReasonCode.DeletedOutside) > 0) RoomMayHaveFreed(target);
    }

    /// <summary>
    /// Olvida lo entregado en esas rutas (o dentro, si son carpetas) sin tocar el disco: deja de contar,
    /// va al historial con la razón <paramref name="reason"/> y se avisa. Lo que se está copiando ahí no se toca.
    /// Devuelve cuántas entregas olvidó.
    /// </summary>
    internal int ForgetDelivered(Target target, IEnumerable<string> rels, ReasonCode reason)
    {
        var forgotten = 0;
        var why = Texts.Reason(reason);
        lock (Sync)
        {
            var root = target.Root;
            var wanted = rels.Select(r => Path.TrimEndingDirectorySeparator(r)).Where(r => r.Length > 0 && r != ".").ToHashSet(Planner.PathComparer);
            if (wanted.Count == 0) return 0;
            // Cada entrega mira su ruta y sus carpetas (pocas), no todas las pedidas: un lote de mil
            // borrados con decenas de miles entregados no congela el candado.
            List<DeliveredFile> gone = [];
            foreach (var d in target.Work.Deliveries.All)
                for (var r = d.RelativePath; !string.IsNullOrEmpty(r); r = Path.GetDirectoryName(r))
                    if (wanted.Contains(r)) { gone.Add(d); break; }
            foreach (var d in gone)
            {
                if (_state.ActiveDestinations.ContainsKey(TargetPaths.Combine(root, d.RelativePath))) continue;
                if (!target.Work.Deliveries.Forget(d.RelativePath)) continue;
                _history.Device(target, HistoryEvent.Deleted, d.RelativePath, "", d.Length, why);
                _hub.Publish(new FileDeleted(0, target.Id, d.RelativePath, d.Length));
                forgotten++;
            }
            if (forgotten > 0)
            {
                target.Work.FreeStale = true;
                _journal.MarkDirty();
            }
        }
        return forgotten;
    }

    private static bool IsInside(string path, string folder) =>
        path.StartsWith(folder + Path.DirectorySeparatorChar, PathCase)
        || path.StartsWith(folder + Path.AltDirectorySeparatorChar, PathCase);

    void IExplorerHost.DeletedOutside(Target target, IReadOnlyList<(string Rel, long Length)> gone, ISet<string> back)
    {
        var root = target.Root;
        var why = Texts.Reason(ReasonCode.DeletedOutside);
        lock (Sync)
        {
            foreach (var (rel, length) in gone)
            {
                if (back.Contains(rel) || _state.ActiveDestinations.ContainsKey(TargetPaths.Combine(root, rel))) continue;
                // Ya no está: una tirada nueva lo vuelve a copiar y deja de contar en el dispositivo.
                target.Work.Deliveries.Forget(rel);
                _history.Device(target, HistoryEvent.Deleted, rel, "", length, why);
                _hub.Publish(new FileDeleted(0, target.Id, rel, length));
            }
            // Se borró desde fuera: el libre cambió y hay que preguntarlo otra vez.
            if (gone.Count > 0) target.Work.FreeStale = true;
        }
        if (gone.Count > 0) RoomMayHaveFreed(target);   // se borró desde fuera: quizá ya cabe algo
    }

    void IExplorerHost.CopiedOutside(Target target, IReadOnlyList<(string Rel, long Length)> arrived)
    {
        var why = Texts.Reason(ReasonCode.CopiedOutside);
        lock (Sync)
            foreach (var (rel, length) in arrived)
                _history.Device(target, HistoryEvent.Copied, rel, "", length, why);
    }

    void IExplorerHost.Renamed(Target target, string oldRel, string newRel)
    {
        lock (Sync)
        {
            target.Work.Deliveries.RenamePrefix(oldRel, newRel, PathCase);
            target.Work.Order.Move(oldRel, newRel);
            target.Work.Order.RenamePrefix(oldRel, newRel, PathCase);
        }
    }

    /// <summary>Hay trabajo vivo en esa ruta (o dentro, si es carpeta). Bajo <see cref="Sync"/>.</summary>
    private bool IsBusy(Target target, string full)
    {
        var inside = WithSeparator(full);
        return _state.Transfers.Values.Any(t => t.Target == target && !t.IsTerminal
            && (Planner.PathComparer.Equals(t.DestinationPath, full)
                || t.DestinationPath.StartsWith(inside, PathCase)
                || full.StartsWith(t.DestinationPath + ".", PathCase) && full.EndsWith(PartFiles.Extension, PathCase)));
    }
}
