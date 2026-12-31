using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Admission;
using Xpress.Engine.Copy.Features.AlreadyThere;
using Xpress.Engine.Copy.Features.Changes;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Dispatch;
using Xpress.Engine.Copy.Features.Failures;
using Xpress.Engine.Copy.Features.History;
using Xpress.Engine.Copy.Features.Inventory;
using Xpress.Engine.Copy.Features.Jobs;
using Xpress.Engine.Copy.Features.KeepAwake;
using Xpress.Engine.Copy.Features.Marker;
using Xpress.Engine.Copy.Features.Memory;
using Xpress.Engine.Copy.Features.Move;
using Xpress.Engine.Copy.Features.NoRoom;
using Xpress.Engine.Copy.Features.Notify;
using Xpress.Engine.Copy.Features.Pause;
using Xpress.Engine.Copy.Features.Pipeline;
using Xpress.Engine.Copy.Features.Planning;
using Xpress.Engine.Copy.Features.Progress;
using Xpress.Engine.Copy.Features.Readers;
using Xpress.Engine.Copy.Features.Retry;
using Xpress.Engine.Copy.Features.Session;
using Xpress.Engine.Copy.Features.Sync;
using Xpress.Engine.Copy.Features.Targets;
using Xpress.Engine.Copy.Features.Transfers;
using Xpress.Engine.Copy.Features.Watchdog;
using Xpress.Engine.Copy.Features.WorkList;
using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy;

/// <summary>
/// Las piezas vivas del motor, ya montadas. Es el único sitio que conoce todas las features: cada una
/// se apunta a sus mensajes y no sabe de las demás. El orden de apuntarse es el orden de las
/// reacciones a un mismo hecho.
/// </summary>
internal sealed class Composition
{
    public required Inbox Inbox { get; init; }
    public required JobIds Ids { get; init; }
    public required JournalWorker Journal { get; init; }
    /// <summary>El historial de serie, si se pidió: se cierra con el motor.</summary>
    public required FileHistorySink? History { get; init; }
    /// <summary>Null: no se pidió que el equipo no se duerma.</summary>
    public required KeepAwakeWorker? Awake { get; init; }
    public required KeptParts Kept { get; init; }
    public required FaultLog Faults { get; init; }
    public required ProbeKit Probes { get; init; }
    public required Language Language { get; init; }
    /// <summary>Los aparatos que conoce el motor.</summary>
    public required DeviceCatalog Devices { get; init; }
    public required SourceFinder Finder { get; init; }
    public required IVolumes Volumes { get; init; }
    public required IDiskSpace Space { get; init; }
    public required SyncPreview Preview { get; init; }
    public required DropPlacer Placer { get; init; }
    public required DiskCheck Disk { get; init; }
    public required ApartCopier Apart { get; init; }
    public required Coordinator Coordinator { get; init; }
    public required BackgroundWork Work { get; init; }
    public required EventHub<CopyEvent> Events { get; init; }
    public required CancellationTokenSource Closing { get; init; }

    /// <summary>Los búferes de los trozos compartidos: se sueltan al cerrar.</summary>
    public required BlockPool Blocks { get; init; }

    /// <summary>La memoria con la que se creó el motor (el techo de <see cref="Blocks"/>).</summary>
    public required MemoryProfile Memory { get; init; }

    public static Composition Build(EngineOptions options, EngineServices services)
    {
        var time = services.Time ?? TimeProvider.System;
        var language = new Language(options.Culture);
        var inbox = new Inbox();
        var faults = new FaultLog(time);
        var work = new BackgroundWork(faults.Add);
        var events = new EventHub<CopyEvent>();
        var closing = new CancellationTokenSource();
        var routes = new Routes();
        var ids = new JobIds();
        var platform = Platform.Current;   // el único sitio que lo pregunta: cada pieza recibe solo su parte
        var store = services.Journal ?? (options.JournalPath is { } path ? new FileJournalStore(path, platform) : null);
        var volumes = new AllVolumes(services.Volumes ?? platform);

        var memory = MemoryPresets.Resolve(options.Memory, MemoryPresets.MachineRam(), options.SharedChunk);

        new MemoryFeature(memory).Register(routes);
        new IdleRam().Register(routes);
        var devices = new DeviceCatalog(new DiskParts(platform, platform, services.Devices ?? new SystemDevices(platform)));
        var scanner = new SourceScanner(volumes, devices, services.Filter ?? new HiddenAndSystemFilter(), new MomentaryPause(inbox), time);
        var targets = new TargetRegistry();
        new TargetsFeature(targets, devices, options.SessionMarkerValidity, options.SharedChunk).Register(routes);
        new ConnectionFeature(targets, options.Timings).Register(routes);
        new MarkerFeature(targets).Register(routes);   // justo detrás: quien pregunte si va a empezar ya ve que se está escribiendo
        new UuidFeature(targets).Register(routes);
        new ChangesFeature(targets).Register(routes);
        var meter = new WriteMeter(time);
        new ProgressFeature(meter, options.Timings.SlowAfter).Register(routes);
        var reads = new ReadMeter();
        new ReadingFeature(reads).Register(routes);
        new PauseFeature(targets, options.PauseLimit).Register(routes);
        new InventoryFeature(targets).Register(routes);   // antes que Jobs: lo entregado se avisa antes de que la tirada termine
        new JobsFeature().Register(routes);
        new PlanningFeature(targets, options.CopyEmptyFiles, options.Timings.BusyPause).Register(routes);
        new UnplannedDrops().Register(routes);
        new AlreadyThereFeature(targets, targets).Register(routes);
        new AdmissionFeature().Register(routes);
        new NoRoomFeature(targets, options.Timings, ids).Register(routes);
        new SyncFeature(targets, targets).Register(routes);
        new TransfersFeature(targets).Register(routes);
        new MoveFeature(targets, targets).Register(routes);
        new FailuresFeature(targets, options.Timings).Register(routes);
        new TransfersWorker(inbox, work, devices).Register(routes);
        new RetryFeature(ids).Register(routes);
        new WorkListFeature(targets).Register(routes);
        new SessionFeature(options.Timings, store is not null).Register(routes);
        new ReadersFeature(options.PauseLimit).Register(routes);
        new DispatchFeature(targets, devices, memory, options.SharedChunk).Register(routes);
        new WatchdogFeature(WatchdogFeature.LimitFor(options.StallTimeout)).Register(routes);
        KeepAwakeWorker? awake = null;
        if (options.KeepAwake)
        {
            new KeepAwakeFeature().Register(routes);
            awake = new KeepAwakeWorker(work, services.Awake ?? platform, language);
            awake.Register(routes);
        }
        var chains = new TargetChains(work, inbox, options.StallTimeout, time);
        chains.Register(routes);
        IPages? pages = options.Memory.Blocks == BlockMemory.Native ? platform : null;
        var blocks = new BlockPool(options.SharedChunk, pages);
        var tokens = new WriteTokens(work, closing.Token);
        tokens.Register(routes);
        var kept = new KeptParts(work, inbox);
        kept.Register(routes);
        routes.Effect<MakeWay>(way =>
        {
            if (chains.Of(way.Target) is { Hold.IsHeld: true } line && (way.Always || line.IsAwaited))
            {
                tokens.MakeWay(way.Target, way.Keep);
            }
        });
        var abandoned = new BackgroundWork(faults.Add);   // lo colgado que se dejó atrás: cerrar no lo espera
        var guard = new IoGuard(options.StallTimeout, time, abandoned, closing.Token);
        var probes = new ProbeKit(inbox, work, abandoned, options.Timings, time);
        new PlanningWorker(probes, scanner, options.PlanBatch, options.StallTimeout, closing.Token).Register(routes);
        new FailuresWorker(probes, devices).Register(routes);
        new ConnectionWorker(probes, devices).Register(routes);
        new MarkerWorker(probes, devices, options.StallTimeout).Register(routes);
        var finder = new SourceFinder(probes, volumes, devices, options.StallTimeout);
        new ReadersWorker(probes, finder).Register(routes);
        new AlreadyThereWorker(probes, devices, options.StallTimeout).Register(routes);
        new NoRoomWorker(probes, devices).Register(routes);
        var journal = new JournalWorker(probes, store);
        journal.Register(routes);
        new SyncWorker(probes, new SyncDisk(devices), options.StallTimeout, closing.Token).Register(routes);
        new MoveWorker(probes, new SourceRemover(devices, services.RecycleBin, services.Throttle), volumes, options.StallTimeout, closing.Token).Register(routes);
        var io = new PipelineContext(inbox, chains, tokens, kept, services.Throttle, services.Memory ?? platform, guard, devices, new AttemptErrors(devices), meter, closing.Token);
        new SmallFileWorker(io).Register(routes);
        new IsolatedWorker(io, pages).Register(routes);
        new SharedReadWorker(io, blocks, reads.Of).Register(routes);
        new MemoryWorker(inbox, io.Memory).Register(routes);
        new RamReturner(work, blocks.Trim, blocks.Native).Register(routes);
        new NotifyWorker(targets, time, language, events).Register(routes);
        var history = services.History is null && options.HistoryDir is { } dir ? new FileHistorySink(dir, platform, time) : null;
        if ((services.History ?? history) is { } sink)
        {
            new HistoryWorker(sink, time, language).Register(routes);
        }

        // La primera lectura de la RAM libre; luego la propia feature la repite cada segundo.
        inbox.Post(new SampleFreeRam());

        return new Composition
        {
            Inbox = inbox,
            Ids = ids,
            Journal = journal,
            Probes = probes,
            History = history,
            Kept = kept,
            Faults = faults,
            Awake = awake,
            Language = language,
            Devices = devices,
            Finder = finder,
            Volumes = volumes,
            Space = platform,
            Preview = new SyncPreview(probes, scanner, devices, options.CopyEmptyFiles, language),
            Placer = new DropPlacer(inbox, scanner, language),
            Disk = new DiskCheck(probes, devices, options.StallTimeout),
            Apart = new ApartCopier(devices, guard, options, time, closing.Token),
            Coordinator = new Coordinator(inbox, routes, time, faults.Add),
            Work = work,
            Events = events,
            Closing = closing,
            Blocks = blocks,
            Memory = memory,
        };
    }

    /// <summary>Cuánto se espera, al cerrar, a que los trabajadores suelten lo que tienen entre manos.</summary>
    private static readonly TimeSpan _closeLimit = TimeSpan.FromSeconds(10);

    /// <summary>Margen para que lo abandonado suelte sus parciales. Con un disco colgado se cierra igual.</summary>
    private static readonly TimeSpan _abandonedLimit = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Cierra las piezas en orden: guarda lo que falta, corta lo que está en marcha, da por cancelado lo que no acabó y suelta
    /// lo demás. Una sola vez.
    /// </summary>
    public async Task CloseAsync(TimeProvider time)
    {
        await Journal.SaveLastAsync().ConfigureAwait(false);   // lo que falta, antes de cortar nada
        await Closing.CancelAsync().ConfigureAwait(false);
        await Work.DrainAsync(_closeLimit, time).ConfigureAwait(false);
        await Task.WhenAny(Kept.DropAllAsync(), Task.Delay(_closeLimit, time)).ConfigureAwait(false);
        // Lo que se cortó a mitad de una operación quita su parcial al volver: casi siempre, al momento.
        await Probes.Abandoned.DrainAsync(_abandonedLimit, time).ConfigureAwait(false);
        await Inbox.AskAsync(new CloseTransfers()).ConfigureAwait(false);
        await Inbox.AskAsync(new CloseJobs()).ConfigureAwait(false);
        await Coordinator.DisposeAsync().ConfigureAwait(false);
        // Lo que se pidió durante el cierre (la marca de un destino recién puesto) empezó después de la primera espera.
        await Task.WhenAll(Work.DrainAsync(_abandonedLimit, time), Probes.Abandoned.DrainAsync(_abandonedLimit, time)).ConfigureAwait(false);
        if (Awake is { } awake)
        {
            await Task.WhenAny(awake.ReleaseAsync(), Task.Delay(_closeLimit, time)).ConfigureAwait(false);
        }

        if (History is { } history)
        {
            // Todo lo que pasó ya está encolado. Con su disco colgado se cierra igual.
            await Task.WhenAny(history.DisposeAsync().AsTask(), Task.Delay(_closeLimit, time)).ConfigureAwait(false);
        }
        Events.Complete();
        Blocks.Clear();
        RamReturner.Collect(compact: !Blocks.Native);   // cerrado el motor, nadie más la pediría
        Closing.Dispose();
        Journal.Dispose();
    }
}
