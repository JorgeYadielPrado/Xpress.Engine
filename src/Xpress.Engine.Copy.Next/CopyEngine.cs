using System.Diagnostics;
using Xpress.Engine.Copy.Next.Features.Memory;
using Xpress.Engine.Copy.Next.Features.Jobs;
using Xpress.Engine.Copy.Next.Features.Pause;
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
        _jobs = new JobStarter(_parts.Inbox);
    }

    public static CopyEngine Create(EngineOptions? options = null, EngineServices? services = null) =>
        new(options ?? new EngineOptions(), services ?? new EngineServices());

    /// <summary>Todos los eventos del motor, desde que se empieza a leer.</summary>
    public IAsyncEnumerable<CopyEvent> Events => _parts.Events.ReadAllAsync();

    /// <summary>
    /// Registra un destino por su raíz. La raíz tiene que existir: el motor nunca la crea (si no está, el
    /// dispositivo no está). La misma raíz es el mismo destino mientras siga conectado, o si vuelve con su
    /// marca de sesión; otro dispositivo en esa ruta es otro destino.
    /// </summary>
    /// <param name="identity">Datos del dispositivo (opcional): sin marca, lo reconocen si vuelve en otra ruta.</param>
    public async Task<CopyTarget> AddTargetAsync(string root, TargetConfig? config = null, DeviceIdentity? identity = null)
    {
        var full = TargetRoots.Existing(root);
        var marker = SessionMarker.Look(full).Session;
        var markedAt = marker is null ? null : SessionMarker.WrittenAt(full);
        // Sin marca, los que podrían ser él por su identidad: se prueba aquí, en el disco, cuáles tienen
        // allí sus ficheros (el coordinador no hace E/S).
        IReadOnlyList<TargetId> evidenced = [];
        if (marker is null && identity is { IsEmpty: false })
        {
            var candidates = await _parts.Inbox.AskAsync(new FindByIdentity(identity)).ConfigureAwait(false);
            evidenced = [.. candidates.Where(c => TargetRoots.HasAny(full, c.Sample)).Select(c => c.Target)];
        }
        var request = new RegisterTarget(full, config ?? new TargetConfig(), marker, markedAt, identity, evidenced);
        return Target(await _parts.Inbox.AskAsync(request).ConfigureAwait(false));
    }

    /// <summary>Los destinos registrados, en orden de alta (sin los retirados).</summary>
    public async Task<IReadOnlyList<CopyTarget>> TargetsAsync() =>
        [.. (await _parts.Inbox.AskAsync(new ListTargets()).ConfigureAwait(false)).Select(Target)];

    /// <summary>El destino de un id (el que traen los eventos).</summary>
    public CopyTarget Target(TargetId id) => new(id, _parts.Inbox, _jobs);

    /// <summary>Copia unas rutas (ficheros o carpetas) a unos destinos. Encola y vuelve al momento.</summary>
    public CopyJob Copy(IReadOnlyList<string> paths, IReadOnlyList<CopyTarget> targets, CopyOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(targets);
        if (paths.Count == 0) throw Texts.Error(m => new ArgumentException(m, nameof(paths)), TextKey.NothingToCopy);
        if (targets.Count == 0) throw Texts.Error(m => new ArgumentException(m, nameof(targets)), TextKey.NoTargets);
        // Los ids de dos motores se repiten: con uno ajeno se copiaría a otro disco.
        if (!targets.All(t => t.BelongsTo(_parts.Inbox))) throw Texts.Error(m => new ArgumentException(m, nameof(targets)), TextKey.UnknownTarget);
        options ??= new CopyOptions();
        if (options.Move is { Removal: SourceRemoval.Recycle } && !_recycles)
            throw Texts.Error(m => new ArgumentException(m, nameof(options)), TextKey.MoveNeedsRecycleBin);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var full = paths.Select(p => Path.GetFullPath(Path.TrimEndingDirectorySeparator(p))).ToList();
        var job = _jobs.Open();
        _parts.Inbox.Post(new StartJob(job.Id, full, [.. targets.Select(t => t.Id)], options));
        return job;
    }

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
        await _parts.Closing.CancelAsync().ConfigureAwait(false);
        await _parts.Work.DrainAsync(CloseLimit, _time).ConfigureAwait(false);
        await _parts.Inbox.AskAsync(new CloseTransfers()).ConfigureAwait(false);
        await _parts.Inbox.AskAsync(new CloseJobs()).ConfigureAwait(false);
        await _parts.Coordinator.DisposeAsync().ConfigureAwait(false);
        _parts.Events.Complete();
        _parts.Blocks.Clear();
        _parts.Closing.Dispose();
    }

    /// <summary>Un fallo del propio motor (un error de programación, no de un fichero): se deja constancia.</summary>
    private static void Fault(Exception error, object source) =>
        Trace.TraceError("Xpress.Engine.Copy.Next fault in {0}: {1}", source, error);
}
