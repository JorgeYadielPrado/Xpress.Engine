namespace Xpress.Engine.Copy.Next.Tests.Oracle;

/// <summary>El motor nuevo (<c>Xpress.Engine.Copy.Next</c>) detrás del arnés.</summary>
internal sealed class NewEngine : IEngineUnderTest
{
    private readonly CopyEngine _engine;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<TargetId, string> _roots = new();

    public NewEngine(EngineSetup setup)
    {
        var services = new EngineServices
        {
            Volumes = setup.VolumeOf is { } of ? new MappedVolume(of) : setup.VolumeRoot is { } root ? new FixedVolume(root) : null,
            Memory = setup.Memory?.FreeRam is { } free ? new FixedFreeRam(free) : null,
            RecycleBin = setup.RecycleBin is { } bin ? new Bin(bin) : null,
            Throttle = setup.Tap is { } tap ? new Tapped(tap, id => _roots.GetValueOrDefault(id, "")) : null,
            Devices = setup.Unplugged is null && setup.FreeSpace is null ? null : new Simulated(setup.Unplugged ?? (_ => false), setup.FreeSpace ?? SystemDevices.Instance.FreeSpace),
        };
        var options = new EngineOptions { CopyEmptyFiles = setup.CopyEmptyFiles };
        if (setup.SharedChunk is { } chunk) options = options with { SharedChunk = chunk };
        if (setup.PlanBatch is { } batch) options = options with { PlanBatch = batch };
        if (setup.StallTimeout is { } stall) options = options with { StallTimeout = stall };
        if (setup.SourceProbeEvery is { } every) options = options with { Timings = options.Timings with { SourceProbeEvery = every } };
        if (setup.DeviceProbeWindow is { } window) options = options with { Timings = options.Timings with { DeviceProbeWindow = window } };
        if (setup.FreeSpaceInterval is { } interval) options = options with { Timings = options.Timings with { FreeSpaceInterval = interval } };
        if (setup.SourceWaitLimit is { } limit) options = options with { Timings = options.Timings with { SourceWaitLimit = limit } };
        if (setup.Memory is { } m)
        {
            options = options with
            {
                Memory = new MemoryOptions
                {
                    Mode = m.Throughput ? MemoryMode.Throughput : MemoryMode.Bounded,
                    SharedRam = m.SharedRam,
                    ProcessRam = m.ProcessRam,
                    ExtraRam = m.ExtraRam,
                    KeepFreeRam = m.KeepFreeRam,
                    LimitRam = m.LimitRam,
                    Blocks = m.Native ? BlockMemory.Native : BlockMemory.Managed,
                },
            };
        }
        _engine = CopyEngine.Create(options, services);
        _watching = WatchAsync();
    }

    private readonly List<string> _started = [];
    private readonly List<Observed> _seen = [];

    public IReadOnlyList<Observed> Seen
    {
        get { lock (_started) return [.. _seen]; }
    }
    private readonly Task _watching;

    public IReadOnlyList<string> Started
    {
        get { lock (_started) return [.. _started]; }
    }

    /// <summary>Se suscribe al momento (antes del primer await) y anota cada fichero que empieza.</summary>
    private async Task WatchAsync()
    {
        await foreach (var e in _engine.Events.ConfigureAwait(false))
                        {
                lock (_started)
                {
                    if (e is FileStarted s) _started.Add(s.Transfer.DestinationPath);
                    _seen.Add(Job.Observe(e));
                }
            }
    }

    public async Task<IReadOnlyList<WorkRow>> WorkAsync(TargetRef target) =>
        [.. (await _engine.WorkAsync((TargetId)target.Handle)).Select(w => new WorkRow(w.Id, w.Path, w.State.ToString(), w.First))];

    public Task<int> WorkCountAsync(TargetRef target) => _engine.WorkCountAsync((TargetId)target.Handle);

    public async Task<IReadOnlyList<WorkRow>> NoRoomAsync(TargetRef target) =>
        [.. (await _engine.NoRoomAsync((TargetId)target.Handle)).Select(n => new WorkRow(n.Id, n.Path, "NoRoom", false))];

    public async Task<IJobUnderTest?> RequeueNoRoomAsync(TargetRef target) =>
        await _engine.RequeueNoRoomAsync((TargetId)target.Handle) is { } job ? new Job(job) : null;

    public Task<int> ClearNoRoomAsync(TargetRef target) => _engine.ClearNoRoomAsync((TargetId)target.Handle);

    public Task<bool> CopyFirstAsync(TargetRef target, object id) => _engine.CopyFirstAsync((TargetId)target.Handle, (TransferId)id);

    public Task<int> RemoveFromWorkAsync(TargetRef target, IReadOnlyList<object> ids) =>
        _engine.RemoveFromWorkAsync((TargetId)target.Handle, [.. ids.Cast<TransferId>()]);

    public Task<bool> CancelFileAsync(TargetRef target, object id) => _engine.CancelFileAsync((TransferId)id);

    public void SetPriority(TargetRef target, int priority) => _engine.SetPriority((TargetId)target.Handle, priority);

    public long RamInUse => _engine.RamInUse;

    public long NativeLiveBytes => _engine.NativeLiveBytes;

    public string Name => "new";

    public async Task<TargetRef> AddTargetAsync(string root, TargetSetup? setup = null)
    {
        setup ??= new TargetSetup();
        var config = new TargetConfig
        {
            Read = setup.Isolated ? ReadMode.Isolated : ReadMode.Shared,
            SmallFiles = setup.SmallFilesShared ? SmallFileCopy.Shared : SmallFileCopy.Direct,
            SessionMarker = !setup.NoSessionMarker,
            AutoRequeueNoRoom = !setup.ManualNoRoom,
        };
        if (setup.SmallFileLimit is { } limit) config = config with { SmallFileLimit = limit };
        var identity = setup.Identity is { } pairs ? DeviceIdentity.Of([.. pairs.Select(p => (p.Key, (string?)p.Value))]) : null;
        var id = await _engine.AddTargetAsync(root, config, identity);
        _roots[id] = root;
        return new TargetRef(id, root);
    }

    public void Pause(TargetRef target, bool atNextFile = false) => _engine.Pause((TargetId)target.Handle, atNextFile ? PauseAt.NextFile : PauseAt.Now);

    public void Resume(TargetRef target) => _engine.Resume((TargetId)target.Handle);

    public void PauseAll() => _engine.PauseAll();

    public void ResumeAll() => _engine.ResumeAll();

    public Task<bool> IsPausedAsync(TargetRef? target = null) => _engine.IsPausedAsync((TargetId?)target?.Handle);

    public void Cancel(TargetRef target) => _engine.Cancel((TargetId)target.Handle);

    public Task<IReadOnlyList<string>> DeliveredAsync(TargetRef target) => _engine.DeliveredAsync((TargetId)target.Handle);

    public Task<bool> IsConnectedAsync(TargetRef target) => _engine.IsConnectedAsync((TargetId)target.Handle);

    public Task ReconnectAsync(TargetRef target, string root) => _engine.ReconnectAsync((TargetId)target.Handle, root);

    public Task<Guid> ResetSessionAsync(TargetRef target) => _engine.ResetSessionAsync((TargetId)target.Handle);

    public async Task<IReadOnlyList<object>> TargetsAsync() => [.. (await _engine.TargetsAsync()).Select(id => (object)id)];

    public void SetAlias(TargetRef target, string? alias) => _engine.SetAlias((TargetId)target.Handle, alias);

    public Task<string?> AliasAsync(TargetRef target) => _engine.AliasAsync((TargetId)target.Handle);

    public async Task<Guid> SessionAsync(TargetRef target) => await _engine.SessionAsync((TargetId)target.Handle) ?? Guid.Empty;

    public IJobUnderTest Copy(IReadOnlyList<string> paths, IReadOnlyList<TargetRef> targets, CopySetup? setup = null)
    {
        setup ??= new CopySetup();
        var ids = targets.Select(t => (TargetId)t.Handle).ToList();
        var options = new CopyOptions { OnlyFiles = setup.OnlyFiles };
        if (setup.Move) options = options with { Move = new MoveOptions { Removal = setup.Recycle ? SourceRemoval.Recycle : SourceRemoval.Delete } };
        if (setup.Retries is { } retries) options = options with { Retries = retries };
        if (setup.RetryDelays is { } delays) options = options with { RetryDelays = delays };
        if (setup.Layout is { } layout) options = options with { Structure = StructureOf(layout, setup.CustomFolder) };
        if (setup.PerTarget is { } per)
            options = options with { StructureOf = t => per.TryGetValue(ids.IndexOf(t), out var s) ? StructureOf(s.Layout, s.Custom) : null };
        return new Job(_engine.Copy(paths, ids, options));
    }

    public async ValueTask DisposeAsync()
    {
        await _engine.DisposeAsync();
        await _watching;
    }

    private static Structure StructureOf(Layout layout, string? custom) => layout switch
    {
        Layout.CustomFolder => Structure.Custom(custom ?? ""),
        _ => new Structure(Enum.Parse<StructureMode>(layout.ToString())),
    };

    private sealed class Job : IJobUnderTest
    {
        private readonly Task<IReadOnlyList<Observed>> _events;
        private readonly CopyJob _job;

        public Job(CopyJob job)
        {
            _job = job;
            Completion = Map(job.Completion);
            _events = Collect(job);
        }

        public Task AddAsync(IReadOnlyList<string> paths) => _job.AddAsync(paths);

        public void Cancel() => _job.Cancel();

        public Task<Outcome> Completion { get; }

        public Task<IReadOnlyList<Observed>> EventsAsync() => _events;

        private static async Task<Outcome> Map(Task<JobResult> completion)
        {
            var r = await completion.ConfigureAwait(false);
            return new Outcome(r.Completed, r.Skipped, r.Failed, r.Cancelled, r.NoRoom, r.SourcesRemoved, r.SourcesKept);
        }

        public static Observed Observe(CopyEvent e) => e switch
        {
            FileSkipped s => new Observed("FileSkipped", s.Code.ToString(), s.Transfer.SourcePath, s.Reason),
            FileCompleted c => new Observed("FileCompleted", null, c.Transfer.SourcePath, null),
            FileFailed f => new Observed("FileFailed", f.Code.ToString(), f.Transfer.SourcePath, f.Reason),
            FileRetrying r => new Observed("FileRetrying", r.Code.ToString(), r.Transfer.SourcePath, r.Reason),
            FileRequeued q => new Observed("FileRequeued", q.Code.ToString(), q.Transfer.SourcePath, q.Reason),
            SourceRemoved r => new Observed("SourceRemoved", r.Recycled ? "Recycled" : "Deleted", r.Path, null),
            SourceKept k => new Observed("SourceKept", k.Code.ToString(), k.Path, k.Reason),
            FilesNoRoom n => new Observed("FilesNoRoom", n.Files.ToString(System.Globalization.CultureInfo.InvariantCulture), null, n.Bytes.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            NoRoomRequeued n => new Observed("NoRoomRequeued", n.Auto ? "Auto" : "Manual", null, n.Files.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            TargetDisconnected d => new Observed("TargetDisconnected", null, d.Root, null),
            TargetReconnected r => new Observed("TargetReconnected", r.How.ToString(), r.NewRoot, null),
            ReconnectAmbiguous a => new Observed("ReconnectAmbiguous", a.Candidates.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), null, null),
            SessionFound s => new Observed("SessionFound", s.Session.ToString(), null, null),
            _ => new Observed(e.GetType().Name, null, null, null),
        };

        private static async Task<IReadOnlyList<Observed>> Collect(CopyJob job)
        {
            var seen = new List<Observed>();
            await foreach (var e in job.ReadEventsAsync().ConfigureAwait(false))
            {
                seen.Add(Observe(e));
            }
            return seen;
        }
    }

    private sealed class FixedFreeRam(long free) : IMemoryProbe
    {
        public long? AvailableRam() => free;
    }

    private sealed class Bin(Action<string> recycle) : IRecycleBin
    {
        public void Recycle(string path) => recycle(path);
    }

    private sealed class Tapped(IoTap tap, Func<TargetId, string> rootOf) : IIoThrottle
    {
        public Task BeforeReadAsync(string path, int size) => tap.ReadAsync();

        public Task BeforeWriteAsync(TargetId target, int size) => tap.WriteAsync(rootOf(target));

        public void BeforeSecure(string destination) => tap.BeforeSecure?.Invoke(destination);
    }

    private sealed class Simulated(Func<string, bool> unplugged, Func<string, long?> freeSpace) : IDeviceProbe
    {
        public long? FreeSpace(string root) => freeSpace(root);

        public bool RootExists(string root) => !unplugged(root) && SystemDevices.Instance.RootExists(root);

        public bool Responds(string root) => !unplugged(root) && SystemDevices.Instance.Responds(root);
    }

    private sealed class MappedVolume(Func<string, string> of) : IVolumes
    {
        public string RootOf(string fullPath) => of(fullPath);
    }

    private sealed class FixedVolume(string root) : IVolumes
    {
        public string RootOf(string fullPath) => root;
    }
}
