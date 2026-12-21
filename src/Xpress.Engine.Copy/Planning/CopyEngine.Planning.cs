using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy;

/// <summary>Planificar una tirada: expandir lo tirado, decidir destino a destino y encolar.</summary>
public sealed partial class CopyEngine
{
    // Fixed: ficheros con su ruta dentro del destino ya decidida (Clonar lista).
    // Deferred: ya esperó a los borrados de sus destinos (vuelve en su orden, no se pone detrás otra vez).
    private sealed record PlanRequest(CopyJob Job, IReadOnlyList<string> Paths, IReadOnlyList<(string Source, string Relative)>? Fixed = null, bool Deferred = false);

    // Las tiradas que esperan a que acabe un borrado en sus destinos, sin frenar el planificador: cuántas
    // hay por destino (una tirada nueva a ese destino va detrás, en orden) y la cadena que las devuelve.
    private readonly Lock _deferSync = new();
    private readonly Dictionary<Target, int> _deferredTargets = [];
    private Task _deferredChain = Task.CompletedTask;

    /// <summary>Encola una petición para planificarla en segundo plano. No bloquea.</summary>
    internal void Enqueue(CopyJob job, IEnumerable<string> paths, IReadOnlyList<(string Source, string Relative)>? fixedItems = null)
    {
        var list = paths.ToList();
        lock (Sync)
        {
            if (job.IsFinished)
                throw Texts.Error(m => new InvalidOperationException(m), MessageCode.JobFinished);
            if (_shutdown.IsCancellationRequested)
                throw new ObjectDisposedException(nameof(CopyEngine));
            job.BeginPlan();
        }
        if (!_plans.Writer.TryWrite(new PlanRequest(job, list, fixedItems)))
            PlanDropped(job);
    }

    private async Task RunPlannerAsync(CancellationToken ct)
    {
        await Task.Yield();
        try
        {
            await foreach (var request in _plans.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                // Un plan malo no puede llevarse por delante al planificador ni dejar el trabajo colgado.
                try
                {
                    if (DeferForDeletes(request, ct)) continue;
                    Plan(request);
                    _health.Clear(MessageCode.HealthPlanner);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    _health.Fault(MessageCode.HealthPlanner, e);
                    PlanDropped(request.Job);
                }
            }
        }
        catch (OperationCanceledException) { /* cierre normal */ }
        Task chain;
        lock (_deferSync) chain = _deferredChain;
        await chain.ConfigureAwait(false);   // nunca lanza: al cerrar, lo que esperaba se da por no planificado
    }

    /// <summary>
    /// Con un borrado en curso en alguno de sus destinos, la tirada espera aparte a que termine (el plan ve
    /// el disco ya borrado) y vuelve a la cola en su orden; mientras, el planificador sigue con las demás.
    /// Una tirada nueva a un destino con tiradas esperando va detrás de ellas. Devuelve si la apartó.
    /// </summary>
    private bool DeferForDeletes(PlanRequest request, CancellationToken ct)
    {
        List<Task> waits;
        lock (Sync) waits = [.. request.Job.Targets.Select(t => t.Work.DeletesDone?.Task).OfType<Task>()];
        lock (_deferSync)
        {
            var behind = !request.Deferred && request.Job.Targets.Any(_deferredTargets.ContainsKey);
            if (waits.Count == 0 && !behind) return false;
            foreach (var t in request.Job.Targets) _deferredTargets[t] = _deferredTargets.GetValueOrDefault(t) + 1;
            _deferredChain = RequeueAfterAsync(request, [.. waits, _deferredChain], ct);
        }
        return true;
    }

    /// <summary>Espera los borrados (y a las tiradas apartadas antes) y devuelve la tirada a la cola. Nunca lanza.</summary>
    private async Task RequeueAfterAsync(PlanRequest request, List<Task> waits, CancellationToken ct)
    {
        await Task.Yield();   // se crea con _deferSync cogido: lo de abajo (que lo coge y avisa) va fuera
        try { await Task.WhenAll(waits).WaitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { /* cierre del engine: abajo se da por no planificada */ }
        lock (_deferSync)
            foreach (var t in request.Job.Targets)
                if (_deferredTargets.TryGetValue(t, out var n) && n > 1) _deferredTargets[t] = n - 1;
                else _deferredTargets.Remove(t);
        if (ct.IsCancellationRequested || !_plans.Writer.TryWrite(request with { Deferred = true })) PlanDropped(request.Job);
    }

    /// <summary>Recorre las rutas, crea las transferencias y las reparte a lectores y escritores.</summary>
    private void Plan(PlanRequest request)
    {
        var job = request.Job;
        var files = new List<SourceFile>();
        var failures = new List<(string Path, Reason Reason)>();
        var volumes = VolumeResolver.Snapshot();
        string VolumeFor(string path) => volumes.VolumeOf(path);
        foreach (var path in request.Paths)
        {
            try { files.AddRange(Planner.Expand([path], VolumeFor, FileFilter, Texts, strict: job.Options.Mode != CopyMode.Copy)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                failures.Add((path, e is FileNotFoundException or DirectoryNotFoundException
                    ? Missing(path) : new Reason(ReasonCode.Other, e.Message)));
            }
        }
        // Clonar lista: cada fichero ya trae su ruta en el destino; se lee solo del original.
        var fixedRelative = new Dictionary<SourceFile, string>(ReferenceEqualityComparer.Instance);
        foreach (var (source, relative) in request.Fixed ?? [])
        {
            var info = new FileInfo(source);
            if (!info.Exists) { failures.Add((source, Missing(source))); continue; }
            var file = new SourceFile(info.FullName, info.Length, info.LastWriteTimeUtc, VolumeFor(info.FullName), null);
            files.Add(file);
            fixedRelative[file] = relative;
        }
        // Orden natural, como la suite y el explorador: «Cap 2» antes que «Cap 10». Es el orden de llegada
        // a la cola y a la lista de trabajo, y el del corte cuando no cabe todo (ver NoRoom).
        files.Sort(static (a, b) =>
        {
            var c = NaturalComparer.Instance.Compare(a.FullPath, b.FullPath);
            return c != 0 ? c : StringComparer.Ordinal.Compare(a.FullPath, b.FullPath);
        });

        // Diferencias, Espejo, Sincronización: primero se borra y se mueve (fuera del candado: es disco),
        // y después se copia lo que falte. Si algún origen no se pudo recorrer, no se borra nada:
        // faltaría en lo tirado y se tomaría por sobrante.
        var mode = job.Options.Mode;
        var synced = mode == CopyMode.Copy ? null
            : job.Targets.ToDictionary(t => t, t => failures.Count > 0
                ? (Work: SyncRefused(t, Texts.Reason(ReasonCode.SourceIncomplete)), Done: default)
                : SyncTarget(t, request.Paths, files, job.Options, VolumeFor));

        // Lo que hay que preguntar a cada dispositivo (espacio libre, tamaño y fecha de lo que ya
        // tiene), en lote y fuera del candado: el driver puede ser lento.
        // Diferencias no copia nada: no hace falta.
        var looks = mode == CopyMode.Differences ? []
            : job.Targets.ToDictionary(t => t, t => LookAt(t, files, fixedRelative, job.Options));

        var move = job.Options.Move is not null;
        var touched = new HashSet<MoveEntry>();
        lock (Sync)
        {
            foreach (var (path, reason) in failures)
            {
                job.PlanFailures++;
                _hub.Publish(new ItemFailed(job.Id, path, reason.Code, reason.Text));
            }

            foreach (var target in job.Targets)
            {
                HashSet<string>? moved = null;
                if (synced is not null)
                {
                    var (work, done) = synced[target];
                    if (work.Refused is { } refused)
                    {
                        job.PlanFailures++;
                        _hub.Publish(new ItemFailed(job.Id, target.Root, refused.Code, refused.Text));
                        continue;   // ese destino no se toca
                    }
                    moved = PublishSync(job, target, done);
                    if (mode == CopyMode.Differences) continue;
                }
                var look = looks[target];
                var free = look.Free;
                // Con ficheros escribiéndose el libre del sistema no es fiable (parcial ya reservado o
                // caché sin soltar): vale la cuenta de la última muestra en quieto, si la hay.
                if (!target.Work.IsQuiet && target.Work.FreeNow(target.Speed.Written) is long counted) free = counted;
                else if (free is not null)
                {
                    target.Work.NoteFree(free, look.Written);   // la foto lo usa ya
                    target.Work.LastFreeUtc = Clock.UtcNow;
                }
                // Lo que aún falta por escribir en ese destino (lo ya escrito ya no está en el libre).
                var reserved = RemainingBytes(target);
                // Cortar en orden: desde el primero que no cabe, ese y lo que lo sigue va a «No caben».
                var noRoomFiles = 0;
                var noRoomBytes = 0L;

                for (var i = 0; i < files.Count; i++)
                {
                    var file = files[i];
                    var relative = look.Relatives[i];
                    var destination = TargetPaths.Combine(target.Root, relative);
                    if (SessionMarker.IsMarker(destination)) continue;   // la marca de sesión nunca se escribe por una copia
                    var volume = file.VolumeRoot;
                    var t = new Transfer(_state.NextTransferId(), job, target, volume, file, destination);
                    job.Attach(t);
                    target.Work.Order.Enqueued(relative, t.Id);   // su sitio en la lista de trabajo: el de llegada
                    // Al mover, la copia que ya va hacia ese fichero de destino se espera antes de quitar el origen.
                    var waitFor = move && _state.ActiveDestinations.TryGetValue(destination, out var active) ? active : null;

                    if (file.Length == 0 && !Options.CopyEmptyFiles)
                        Skip(t, ReasonCode.EmptyFile);
                    else if (Planner.PathComparer.Equals(destination, file.FullPath))
                        Skip(t, ReasonCode.SameFile);
                    else if (_state.ActiveDestinations.ContainsKey(destination))
                        Skip(t, ReasonCode.AlreadyQueued);
                    else if (moved is not null && moved.Contains(destination))
                        Skip(t, ReasonCode.MovedInPlace);
                    else if ((job.Options.SkipIdentical || mode != CopyMode.Copy) && look.Stats?[i] is { } there && Planner.IsIdentical(file, there, job.Options.IdenticalTolerance))
                        Skip(t, ReasonCode.AlreadyThere);
                    else if (free is long available && (noRoomFiles > 0 || reserved + file.Length > available))
                    {
                        NoRoom(t);
                        noRoomFiles++;
                        noRoomBytes += file.Length;
                    }
                    else
                    {
                        reserved += file.Length;
                        target.Work.NoRoom.RemovePath(RelativeOf(t));   // ya va hacia ahí: deja de esperar sitio
                        t.IsRecopy = IsDelivered(target, relative);
                        // Entregado pero ya no está (borrado fuera y aún sin aviso): deja de contar ya,
                        // y el total vuelve a sumarlo desde ahora como pendiente, no al terminar.
                        if (t.IsRecopy && target.Work.Deliveries.Contains(relative) && !look.Present(i))
                            target.Work.Deliveries.Forget(relative);
                        t.Returning = t.IsRecopy && !target.Work.Deliveries.Contains(relative);
                        // Una tirada nueva: lo cancelado antes deja de pesar en el progreso.
                        target.Work.CancelledRecentFiles = 0;
                        target.Work.CancelledRecentBytes = 0;
                        Count(t, +1);
                        job.Open++;
                        _state.Transfers[t.Id] = t;
                        _state.Use(t);
                        _state.ActiveDestinations[destination] = t;
                        Enqueue(t);
                    }
                    if (move) NoteMoveLeg(job, file, t, relative, t.SkipCode == ReasonCode.AlreadyQueued ? waitFor : null, touched);
                }
                if (noRoomFiles > 0) _hub.Publish(new FilesNoRoom(job.Id, target.Id, noRoomFiles, noRoomBytes, free!.Value));
            }
            // Lo que ya está en todos los destinos se puede quitar ya (y lo imposible se queda ya).
            foreach (var entry in touched) EvaluateMove(entry);
            job.EndPlan();
            job.TryFinish(_hub);
            _journal.MarkDirty();
        }
        Kick();
    }

    /// <summary>
    /// Lo que se pregunta a un destino para planificar, de una vez y fuera del candado: la ruta de
    /// cada fichero en él (su estructura), el espacio libre y, para omitir idénticos o lo entregado
    /// que se haya borrado, el tamaño y la fecha de lo que ya tiene.
    /// </summary>
    private DeviceLook LookAt(Target target, List<SourceFile> files, Dictionary<SourceFile, string> fixedRelative, CopyOptions options)
    {
        // Cada destino con su estructura: el cliente puede dar una distinta a cada uno.
        var structure = StructureFor(options, target);
        var relatives = files.Select(file => fixedRelative.TryGetValue(file, out var cloned) ? cloned
            : StructureResolver.Relative(file, structure, options.OnlyFiles)).ToList();
        var driver = target.Driver;
        var written = target.Speed.Written;
        long? free;
        try { free = driver.FreeSpace(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            free = null;   // no se sabe: no se comprueba (como cuando el sistema no lo dice)
        }

        // Para omitir idénticos hace falta todo; si no, solo lo ya entregado (por si se borró).
        IReadOnlyList<int> asked;
        if (options.SkipIdentical || options.Mode != CopyMode.Copy) asked = [.. Enumerable.Range(0, files.Count)];
        else lock (Sync) asked = [.. Enumerable.Range(0, files.Count).Where(i => target.Work.Deliveries.Contains(relatives[i]))];

        var stats = new TargetFileStat?[files.Count];
        var known = asked.Count > 0;
        if (known)
        {
            try
            {
                var answer = driver.Stat([.. asked.Select(i => PartFiles.Normalize(relatives[i]))]);
                for (var k = 0; k < asked.Count; k++) stats[asked[k]] = answer[k];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                known = false;   // no se sabe qué hay: nada se da por idéntico ni por borrado
            }
        }
        var looked = new bool[files.Count];
        if (known) foreach (var i in asked) looked[i] = true;
        return new DeviceLook(relatives, free, known ? stats : null, looked, written);
    }

    /// <summary>
    /// Lo que se sabe de un destino al planificar (ver <see cref="LookAt"/>). <see cref="Stats"/> es null
    /// si no se pudo mirar; <see cref="Looked"/> dice qué ficheros se miraron.
    /// </summary>
    private sealed record DeviceLook(List<string> Relatives, long? Free, TargetFileStat?[]? Stats, bool[] Looked, long Written)
    {
        /// <summary>¿Sigue en el dispositivo? Si no se miró, se da por que sí (no se olvida nada).</summary>
        public bool Present(int i) => !Looked[i] || Stats![i] is not null;
    }

    private void PlanDropped(CopyJob job)
    {
        lock (Sync)
        {
            job.EndPlan();
            job.TryFinish(_hub);
        }
    }

    /// <summary>Un origen que no existe: si se movió en la sesión, se dice así.</summary>
    private Reason Missing(string path)
    {
        lock (Sync) return Texts.Reason(_moves.WasMoved(Path.GetFullPath(path)) ? ReasonCode.SourceMoved : ReasonCode.SourceMissing);
    }

    /// <summary>La estructura de un destino en un trabajo: la que diga el cliente para él, o la general.</summary>
    private static Structure StructureFor(CopyOptions options, Target target) =>
        options.StructureOf?.Invoke(target) ?? options.Structure;
}
