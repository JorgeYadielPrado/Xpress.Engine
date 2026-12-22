using System.Diagnostics;
using System.Globalization;
using Xpress.Engine.Copy.Next.Features.Memory;
using Xpress.Engine.Copy.Next.Features.Inventory;
using Xpress.Engine.Copy.Next.Features.Jobs;
using Xpress.Engine.Copy.Next.Features.Pause;
using Xpress.Engine.Copy.Next.Features.Planning;
using Xpress.Engine.Copy.Next.Features.Progress;
using Xpress.Engine.Copy.Next.Features.Session;
using Xpress.Engine.Copy.Next.Features.Targets;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next;

/// <summary>
/// La fachada del motor: valida lo que le piden y lo manda al coordinador. No guarda estado de copia ni
/// decide nada; <see cref="Copy"/> nunca bloquea. Lo que es de un destino se le pide a él
/// (<see cref="CopyTarget"/>), y lo de una tirada, a ella (<see cref="CopyJob"/>).
/// </summary>
internal sealed class CopyEngine : IAsyncDisposable
{
    /// <summary>Cuánto se espera, al cerrar, a que los trabajadores suelten lo que tienen entre manos.</summary>
    private static readonly TimeSpan CloseLimit = TimeSpan.FromSeconds(10);

    /// <summary>Margen para que lo abandonado suelte sus parciales. Con un disco colgado se cierra igual.</summary>
    private static readonly TimeSpan AbandonedLimit = TimeSpan.FromSeconds(1);

    private readonly Composition _parts;
    private readonly TimeProvider _time;
    private readonly bool _recycles;
    private readonly JobStarter _jobs;
    private int _disposed;

    private CopyEngine(EngineOptions options, EngineServices services)
    {
        _time = services.Time ?? TimeProvider.System;
        _recycles = services.RecycleBin is not null;
        _parts = Composition.Build(options, services, Fault);
        _jobs = new JobStarter(_parts.Inbox, _parts.Ids);
    }

    public static CopyEngine Create(EngineOptions? options = null, EngineServices? services = null) =>
        new(options ?? new EngineOptions(), services ?? new EngineServices());

    /// <summary>Todos los eventos del motor, desde que se empieza a leer.</summary>
    public IAsyncEnumerable<CopyEvent> Events => _parts.Events.ReadAllAsync();

    /// <summary>
    /// El idioma de los textos. Se puede cambiar mientras copia: lo que se diga después sale en el nuevo. Null, inglés.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public CultureInfo Culture
    {
        get => _parts.Language.Current;
        set => _parts.Language.Current = value!;
    }

    /// <summary>
    /// La frase de cada evento, en el idioma del motor, con el alias o la raíz de cada destino. Sin esto no hay que
    /// traducir nada en la interfaz.
    /// </summary>
    public async Task<string> DescribeAsync(CopyEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var names = await _parts.Inbox.AskAsync(new GetNames()).ConfigureAwait(false);
        return EventTexts.Describe(e, Culture, id => names.GetValueOrDefault(id, $"#{id.Value}"));
    }

    /// <summary>El mensaje de un error del motor en su idioma; si no es suyo, el que traiga.</summary>
    public string Describe(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return Texts.Describe(error, Culture);
    }

    /// <summary>
    /// Registra un destino por su raíz. La raíz tiene que existir: el motor nunca la crea (si no está, el
    /// dispositivo no está). La misma raíz es el mismo destino mientras siga conectado, o si vuelve con su
    /// marca de sesión; otro dispositivo en esa ruta es otro destino.
    /// </summary>
    /// <param name="data">
    /// Lo que se sabe del dispositivo (opcional): si es una memoria, copia aislada mientras no se diga otra cosa; y su
    /// identidad lo reconoce sin marca si vuelve en otra ruta.
    /// </param>
    public async Task<CopyTarget> AddTargetAsync(string root, TargetConfig? config = null, DeviceData? data = null)
    {
        var full = _parts.Devices.Existing(root);
        var device = _parts.Devices.Make(full, data ?? DeviceData.Unknown);
        var identity = device.Data.Identity;
        config = (config ?? new TargetConfig()).On(device);
        if (!config.CanWrite(config.WriteMode, _parts.Blocks.Chunk)) throw Texts.Error(m => new ArgumentException(m), TextKey.UnbufferedChunkAlignment);
        var marker = device.Marker.Look(full).Session;
        var markedAt = marker is null ? null : device.Marker.WrittenAt(full);
        // Sin marca, los que podrían ser él por su identidad: se prueba aquí, en el disco, cuáles tienen
        // allí sus ficheros (el coordinador no hace E/S).
        IReadOnlyList<TargetId> evidenced = [];
        if (marker is null && !identity.IsEmpty)
        {
            var candidates = await _parts.Inbox.AskAsync(new FindByIdentity(identity)).ConfigureAwait(false);
            evidenced = [.. candidates.Where(c => device.HasAny(full, c.Sample)).Select(c => c.Target)];
        }
        var request = new RegisterTarget(device, config, marker, markedAt, evidenced);
        return Target(await _parts.Inbox.AskAsync(request).ConfigureAwait(false));
    }

    /// <summary>Los destinos registrados, en orden de alta (sin los retirados).</summary>
    public async Task<IReadOnlyList<CopyTarget>> TargetsAsync() =>
        [.. (await _parts.Inbox.AskAsync(new ListTargets()).ConfigureAwait(false)).Select(Target)];

    /// <summary>El destino de un id (el que traen los eventos).</summary>
    public CopyTarget Target(TargetId id) => new(id, _parts.Inbox, _jobs, _parts.Disk, _parts.Devices);

    /// <summary>
    /// La lectura de un disco de origen, para pausarla, cancelarla, darle ayuda o cambiarla a otro. El disco, como sale
    /// en <see cref="EngineSnapshot.Readers"/>: su raíz (<c>D:\</c>, <c>/Volumes/Series</c>).
    /// </summary>
    public CopyReader Reader(string volume)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(volume);
        return new CopyReader(volume, _parts.Inbox, _parts.Finder);
    }

    /// <summary>Copia unas rutas (ficheros o carpetas) a unos destinos. Encola y vuelve al momento.</summary>
    public CopyJob Copy(IReadOnlyList<string> paths, IReadOnlyList<CopyTarget> targets, CopyOptions? options = null)
    {
        options ??= new CopyOptions();
        var full = Check(paths, targets, options);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var job = _jobs.Open();
        _parts.Inbox.Post(new StartJob(job.Id, full, [.. targets.Select(t => t.Id)], options));
        return job;
    }

    /// <summary>
    /// Lo que haría esa tirada en cada destino, sin tocar nada: qué se borraría, qué se movería y qué se
    /// copiaría. Para confirmar antes, porque borrar no se deshace.
    /// </summary>
    public Task<IReadOnlyList<SyncPlan>> PlanSyncAsync(IReadOnlyList<string> paths, IReadOnlyList<CopyTarget> targets, CopyOptions options, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        return _parts.Preview.PlanAsync(Check(paths, targets, options), [.. targets.Select(t => t.Id).Distinct()], options, cancel);
    }

    /// <summary>Lo pedido tiene sentido; devuelve las rutas completas.</summary>
    private List<string> Check(IReadOnlyList<string> paths, IReadOnlyList<CopyTarget> targets, CopyOptions options)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(targets);
        if (paths.Count == 0) throw Texts.Error(m => new ArgumentException(m, nameof(paths)), TextKey.NothingToCopy);
        if (targets.Count == 0) throw Texts.Error(m => new ArgumentException(m, nameof(targets)), TextKey.NoTargets);
        Check(targets);
        if (options.Move is not null && options.Mode != CopyMode.Copy) throw Texts.Error(m => new ArgumentException(m, nameof(options)), TextKey.MoveOnlyCopies);
        if (options.Move is { Removal: SourceRemoval.Recycle } && !_recycles)
            throw Texts.Error(m => new ArgumentException(m, nameof(options)), TextKey.MoveNeedsRecycleBin);
        return paths.Select(p => Path.GetFullPath(Path.TrimEndingDirectorySeparator(p))).ToList();
    }

    /// <summary>
    /// La sesión tal como está, para guardarla con nombre (<see cref="SavedSession.Write(string)"/>). Null si no hay nada
    /// que recordar.
    /// </summary>
    public async Task<SavedSession?> SessionAsync() =>
        (await _parts.Inbox.AskAsync(new CollectSession()).ConfigureAwait(false)).Build(_time.GetUtcNow());

    /// <summary>
    /// Sigue una sesión guardada, en una tirada con lo que faltaba. Cada disco vuelve con lo que tenía; el que no
    /// esté espera desconectado y sigue solo cuando aparezca. Lo que ya está completo no se vuelve a copiar.
    /// </summary>
    public Task<CopyJob> RestoreAsync(SavedSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return new SessionRestorer(_parts.Probes, _parts.Devices, _jobs, _recycles).RestoreAsync(session);
    }

    /// <summary>
    /// Da a otros destinos lo mismo que tiene <paramref name="from"/> en la sesión (lo entregado y lo que va
    /// en camino), en las mismas rutas. Se lee siempre del origen original, nunca de <paramref name="from"/>:
    /// lo que ya no esté allí cuenta como fallo. Lo cancelado y lo fallido no se clona. Clonar solo copia.
    /// </summary>
    public async Task<CopyJob> CloneAsync(CopyTarget from, IReadOnlyList<CopyTarget> to, CopyOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        Check([from, .. to]);
        if (to.Count == 0) throw Texts.Error(m => new ArgumentException(m, nameof(to)), TextKey.NoTargets);
        if (to.Contains(from)) throw Texts.Error(m => new ArgumentException(m, nameof(to)), TextKey.CloneSourceIsTarget);
        options ??= new CopyOptions();
        if (options.Move is not null || options.Mode != CopyMode.Copy) throw Texts.Error(m => new ArgumentException(m, nameof(options)), TextKey.CloneOnlyCopies);

        // Primero lo que va en camino: si algo llega entre las dos preguntas, sale en la segunda.
        var open = await _parts.Inbox.AskAsync(new GetOpen(from.Id)).ConfigureAwait(false);
        var files = new Dictionary<string, string>(Paths.Comparer);
        foreach (var (relative, source) in await _parts.Inbox.AskAsync(new GetSources(from.Id)).ConfigureAwait(false)) files[relative] = source;
        foreach (var (relative, source) in open) files[relative] = source;   // va a quedar esto
        if (files.Count == 0) throw Texts.Error(m => new InvalidOperationException(m), TextKey.CloneSourceEmpty);

        var job = _jobs.Open();
        var ordered = files.OrderBy(f => f.Key, NaturalOrder.Instance).Select(f => new FixedFile(f.Value, f.Key)).ToList();
        _parts.Inbox.Post(new StartFixedJob(job.Id, ordered, [.. to.Select(t => t.Id)], options));
        return job;
    }

    /// <summary>Los ids de dos motores se repiten: con un destino ajeno se copiaría a otro disco.</summary>
    private void Check(IReadOnlyList<CopyTarget> targets)
    {
        if (!targets.All(t => t.BelongsTo(_parts.Inbox))) throw Texts.Error(m => new ArgumentException(m, nameof(targets)), TextKey.UnknownTarget);
    }

    /// <summary>
    /// Cómo está todo ahora: cada destino con lo que hay, lo que falta, su velocidad, su espacio y lo que copia. Para
    /// pintar una interfaz cada medio segundo o así.
    /// </summary>
    public async Task<EngineSnapshot> SnapshotAsync() =>
        (await _parts.Inbox.AskAsync(new TakePhoto()).ConfigureAwait(false)).Build(RamInUse, _parts.Memory.SharedRam);

    /// <summary>Pausa general: todo para en el acto. Al quitarla, cada destino vuelve a lo que tenía.</summary>
    public void PauseAll() => _parts.Inbox.Post(new PauseAll());

    /// <summary>Quita la pausa general.</summary>
    public void ResumeAll() => _parts.Inbox.Post(new ResumeAll());

    /// <summary>Si hay pausa general.</summary>
    public Task<bool> IsPausedAsync() => _parts.Inbox.AskAsync(new GetPaused(null));

    /// <summary>
    /// Cancela un fichero hacia su destino; los demás destinos siguen. Si se escribía, termina como cancelado
    /// después de quitar su parcial. Contesta si estaba vivo.
    /// </summary>
    public Task<bool> CancelFileAsync(TransferId transfer) => _parts.Inbox.AskAsync(new CancelTransfer(transfer));

    /// <summary>
    /// La memoria vigente. Su techo (<see cref="MemoryProfile.SharedRam"/>) es el objetivo: el efectivo es
    /// el del motor creado.
    /// </summary>
    public Task<MemoryProfile> MemoryAsync() => _parts.Inbox.AskAsync(new GetMemory());

    /// <summary>
    /// Cambia la memoria en marcha, para lo que empiece después. Un preset se vuelve a resolver para este
    /// equipo (no se aceptan valores sueltos a medias). Devuelve si el techo cambia y hace falta crear el
    /// motor de nuevo para tenerlo.
    /// </summary>
    public Task<bool> ApplyMemoryAsync(MemoryProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var resolved = MemoryPresets.For(profile.Preset, MemoryPresets.MachineRam(), _parts.Blocks.Chunk) ?? profile;
        // Los mismos límites que al crear el motor.
        _ = new MemoryOptions
        {
            SharedRam = resolved.SharedRam,
            ProcessRam = resolved.ProcessRam,
            ExtraRam = resolved.ExtraRam,
            KeepFreeRam = resolved.KeepFreeRam,
        };
        return _parts.Inbox.AskAsync(new ApplyMemory(resolved));
    }

    /// <summary>RAM de trozos compartidos en uso: leída y aún sin escribir (sin trabajo, 0).</summary>
    internal long RamInUse => (long)_parts.Blocks.InUse * _parts.Blocks.Chunk;

    /// <summary>Bytes de memoria nativa pedidos al sistema (0 con búferes gestionados o sin trabajo).</summary>
    internal long NativeLiveBytes => _parts.Blocks.Native ? _parts.Blocks.LiveBytes : 0;

    /// <summary>Búferes de trozos compartidos en uso y guardados (diagnóstico: sin trabajo, los dos a 0).</summary>
    internal (int InUse, int Idle) Blocks => (_parts.Blocks.InUse, _parts.Blocks.Idle);

    /// <summary>
    /// Cierra el motor: corta lo que está en marcha (los parciales se quitan), y toda tirada termina con
    /// lo que no acabó como cancelado.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await _parts.Journal.SaveLastAsync().ConfigureAwait(false);   // lo que falta, antes de cortar nada
        await _parts.Closing.CancelAsync().ConfigureAwait(false);
        await _parts.Work.DrainAsync(CloseLimit, _time).ConfigureAwait(false);
        // Lo que se cortó a mitad de una operación quita su parcial al volver: casi siempre, al momento.
        await _parts.Probes.Abandoned.DrainAsync(AbandonedLimit, _time).ConfigureAwait(false);
        await _parts.Inbox.AskAsync(new CloseTransfers()).ConfigureAwait(false);
        await _parts.Inbox.AskAsync(new CloseJobs()).ConfigureAwait(false);
        await _parts.Coordinator.DisposeAsync().ConfigureAwait(false);
        if (_parts.History is { } history)
        {
            // Todo lo que pasó ya está encolado. Con su disco colgado se cierra igual.
            await Task.WhenAny(history.DisposeAsync().AsTask(), Task.Delay(CloseLimit, _time)).ConfigureAwait(false);
        }
        _parts.Events.Complete();
        _parts.Blocks.Clear();
        _parts.Closing.Dispose();
        _parts.Journal.Dispose();
    }

    /// <summary>Un fallo del propio motor (un error de programación, no de un fichero): se deja constancia.</summary>
    private static void Fault(Exception error, object source) =>
        Trace.TraceError("Xpress.Engine.Copy.Next fault in {0}: {1}", source, error);
}
