using Old = Xpress.Engine.Copy;

namespace Xpress.Engine.Copy.Next.Tests.Oracle;

/// <summary>El motor viejo (<c>Xpress.Engine.Copy</c>) detrás del arnés: el comportamiento de referencia.</summary>
internal sealed class OldEngine : IEngineUnderTest
{
    private readonly Old.CopyEngine _engine;
    private readonly Func<string, long?>? _freeSpace;

    public OldEngine(EngineSetup setup)
    {
        var services = new Old.EngineServices
        {
            VolumeResolver = setup.VolumeOf is { } of ? new MappedVolume(of) : setup.VolumeRoot is { } root ? new FixedVolume(root) : null,
            RecycleBin = setup.RecycleBin is { } bin ? new Bin(bin) : null,
            Throttle = setup.Tap is { } tap ? new Tapped(tap) : null,
            DeviceProbe = setup.Unplugged is { } unplugged ? new Unpluggable(unplugged) : null,
        };
        var options = new Old.EngineOptions { CopyEmptyFiles = setup.CopyEmptyFiles };
        if (setup.JournalPath is not null || setup.HistoryDir is not null) options = options with { Storage = new() { JournalPath = setup.JournalPath, HistoryDir = setup.HistoryDir } };
        if (setup.SharedChunk is { } chunk) options = options with { SharedChunk = chunk };
        if (setup.StallTimeout is { } stall) options = options with { StallTimeout = stall };
        if (setup.Memory is { } m)
        {
            options = options with
            {
                Memory = new Old.MemoryOptions
                {
                    Mode = m.Throughput ? Old.MemoryMode.Throughput : Old.MemoryMode.Bounded,
                    SharedRam = m.SharedRam,
                    ProcessRam = m.ProcessRam,
                    ExtraRam = m.ExtraRam,
                    KeepFreeRam = m.KeepFreeRam,
                    LimitRam = m.LimitRam,
                    Blocks = m.Native ? Old.BlockMemory.Native : Old.BlockMemory.Managed,
                    Probe = m.FreeRam is { } free ? new FixedFreeRam(free) : Old.MemoryProbe.Default,
                },
            };
        }
        _engine = Old.CopyEngine.Create(options, services);
        if (setup.SourceProbeEvery is { } every) SetTiming(_engine, every, "ProbeBackoff", "NetworkProbeWindow");
        if (setup.DeviceProbeWindow is { } window) SetTiming(_engine, window, "DeviceProbeWindow");
        if (setup.JournalPath is not null) SetTiming(_engine, TimeSpan.Zero, "JournalDelay");
        if (setup.FreeSpaceInterval is { } interval) SetTiming(_engine, interval, "FreeSpaceInterval");
        _freeSpace = setup.FreeSpace;
        if (setup.SourceWaitLimit is { } limit) SetTiming(_engine, limit, "SourceWaitLimit");
        _watching = WatchAsync(_stop.Token);
    }

    // Los tiempos de las sondas del viejo son internos (no los ve este ensamblado): se ponen por reflexión, solo aquí.
    private static void SetTiming(Old.CopyEngine engine, TimeSpan value, params string[] names)
    {
        const System.Reflection.BindingFlags Inner = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var timings = typeof(Old.CopyEngine).GetProperty("Timings", Inner)!.GetValue(engine)!;
        foreach (var name in names) timings.GetType().GetProperty(name, Inner)!.SetValue(timings, value);
    }

    private readonly List<string> _started = [];
    private readonly List<Observed> _seen = [];

    public IReadOnlyList<Observed> Seen
    {
        get { lock (_started) return [.. _seen]; }
    }
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _watching;

    public IReadOnlyList<string> Started
    {
        get { lock (_started) return [.. _started]; }
    }

    private async Task WatchAsync(CancellationToken stop)
    {
        try
        {
            await foreach (var e in _engine.SubscribeEvents(stop).ConfigureAwait(false))
                            {
                lock (_started)
                {
                    if (e is Old.FileStarted s) _started.Add(s.Transfer.DestinationPath);
                    _seen.Add(Job.Observe(e));
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Se deja de mirar al cerrar el arnés.
            return;
        }
    }

    private static Old.TargetWorkList Work(TargetRef target) => ((Old.Target)target.Handle).WorkList;

    public Task<IReadOnlyList<WorkRow>> WorkAsync(TargetRef target) =>
        Task.FromResult<IReadOnlyList<WorkRow>>([.. Work(target).GetItems().Select(w => new WorkRow(w.Id, w.Path, w.State.ToString(), w.First))]);

    public Task<int> WorkCountAsync(TargetRef target) => Task.FromResult(Work(target).Count);

    public Task<IReadOnlyList<WorkRow>> NoRoomAsync(TargetRef target) =>
        Task.FromResult<IReadOnlyList<WorkRow>>([.. Work(target).GetNoRoom().Select(n => new WorkRow(n.Id, n.Path, "NoRoom", false))]);

    public Task<IJobUnderTest?> RequeueNoRoomAsync(TargetRef target, string? onlyPath = null) =>
        Task.FromResult<IJobUnderTest?>(Work(target).RequeueNoRoom(onlyPath is null ? null : Work(target).GetNoRoom().Where(i => i.Path == onlyPath).Select(i => i.Id)) is { } job ? new Job(job) : null);

    public Task<int> ClearNoRoomAsync(TargetRef target) => Task.FromResult(Work(target).ClearNoRoom());

    public Task<bool> CopyFirstAsync(TargetRef target, object id) => Task.FromResult(Work(target).CopyFirst((long)id));

    public Task<int> RemoveFromWorkAsync(TargetRef target, IReadOnlyList<object> ids) =>
        Task.FromResult(Work(target).Remove(ids.Cast<long>()));

    public Task<bool> CancelFileAsync(TargetRef target, object id) => Task.FromResult(Work(target).Cancel((long)id));

    public void PauseReader(string volume) => _engine.Readers[volume].Pause();

    public void ResumeReader(string volume) => _engine.Readers[volume].Resume();

    public Task<int> CancelReaderAsync(string volume) => Task.FromResult(_engine.Readers[volume].Cancel());

    public void SetParallel(string volume, int parallel) => _engine.Readers[volume].SetParallel(parallel);

    public Task<(int Files, string Folder)?> AddHelperAsync(string volume, string folder)
    {
        var added = _engine.Readers[volume].AddHelper(folder);
        return Task.FromResult<(int, string)?>(added.Added ? (added.Files, added.Folder!) : null);
    }

    public Task<Switching> SwitchAsync(string volume, string folder)
    {
        var done = _engine.Readers[volume].SwitchTo(folder);
        return Task.FromResult(new Switching(done.Switched, done.Files, done.FromFolder, done.ToFolder, done.Missing));
    }

    public void SetPriority(TargetRef target, int priority) => ((Old.Target)target.Handle).Priority = priority;

    public long RamInUse => _engine.GetSnapshot().SharedRamInUse;

    public long NativeLiveBytes => _engine.Memory.NativeLiveBytes;

    public string Name => "old";

    public Task<TargetRef> AddTargetAsync(string root, TargetSetup? setup = null)
    {
        setup ??= new TargetSetup();
        var config = new Old.TargetConfig
        {
            Read = setup.Isolated ? Old.Read.Isolated(setup.IsolatedRead?.Chunk, setup.IsolatedRead?.Ram) : Old.Read.Shared(),
            SmallFiles = setup.SmallFilesShared ? Old.SmallFileCopy.Shared : Old.SmallFileCopy.Direct,
            SessionMarker = !setup.NoSessionMarker,
            AutoRequeueNoRoom = !setup.ManualNoRoom,
            WriteMode = setup.Unbuffered ? Old.WriteMode.Unbuffered : Old.WriteMode.Buffered,
        };
        if (setup.SmallFileLimit is { } limit) config = config with { SmallFileLimit = limit };
        var identity = setup.Identity is { } pairs ? Old.DeviceIdentity.Of([.. pairs.Select(p => (p.Key, (string?)p.Value))]) : null;
        var target = _freeSpace is { } free
            ? _engine.AddTarget(new SpaceDriver(root, free), config, identity)
            : _engine.AddTarget(root, config, identity);
        return Task.FromResult(new TargetRef(target, root));
    }

    public Task<bool> IsConnectedAsync(TargetRef target) => Task.FromResult(((Old.Target)target.Handle).IsConnected);

    public Task ReconnectAsync(TargetRef target, string root)
    {
        ((Old.Target)target.Handle).Reconnect(root);
        return Task.CompletedTask;
    }

    public Task<Guid> ResetSessionAsync(TargetRef target) => Task.FromResult(((Old.Target)target.Handle).ResetSession());

    public Task<IReadOnlyList<object>> TargetsAsync() => Task.FromResult<IReadOnlyList<object>>([.. _engine.Targets.Cast<object>()]);

    public void SetAlias(TargetRef target, string? alias) => ((Old.Target)target.Handle).Alias = alias;

    public Task<string?> AliasAsync(TargetRef target) => Task.FromResult(((Old.Target)target.Handle).Alias);

    public Task<Guid> SessionAsync(TargetRef target) => Task.FromResult(((Old.Target)target.Handle).SessionId);

    public void Pause(TargetRef target, bool atNextFile = false) => ((Old.Target)target.Handle).Pause(atNextFile ? Old.PauseAt.NextFile : Old.PauseAt.Now);

    public void Resume(TargetRef target) => ((Old.Target)target.Handle).Resume();

    public void PauseAll() => _engine.Pause();

    public void ResumeAll() => _engine.Resume();

    public Task<bool> IsPausedAsync(TargetRef? target = null) =>
        Task.FromResult(target is null ? _engine.IsPaused : ((Old.Target)target.Handle).IsPaused);

    public void Cancel(TargetRef target) => ((Old.Target)target.Handle).Cancel();

    public Task<int> ForgetDeliveredAsync(TargetRef target, IReadOnlyList<string> paths) => Task.FromResult(((Old.Target)target.Handle).ForgetDelivered(paths));

    public Task<IReadOnlyList<string>> DeliveredAsync(TargetRef target) =>
        Task.FromResult<IReadOnlyList<string>>([.. ((Old.Target)target.Handle).GetDelivered().Select(d => d.RelativePath).Order(StringComparer.Ordinal)]);

    public IJobUnderTest Copy(IReadOnlyList<string> paths, IReadOnlyList<TargetRef> targets, CopySetup? setup = null)
    {
        setup ??= new CopySetup();
        var olds = targets.Select(t => (Old.Target)t.Handle).ToList();
        return new Job(_engine.Copy(paths, olds, OptionsOf(setup, olds)));
    }

    private static Old.CopyOptions OptionsOf(CopySetup setup, List<Old.Target> olds)
    {
        var options = new Old.CopyOptions { OnlyFiles = setup.OnlyFiles };
        options = options with { Mode = (Old.CopyMode)(int)setup.Mode };
        if (setup.SkipIdentical is { } skip) options = options with { SkipIdentical = skip };
        if (setup.Move) options = options with { Move = new Old.MoveOptions { Removal = setup.Recycle ? Old.SourceRemoval.Recycle : Old.SourceRemoval.Delete } };
        if (setup.Retries is { } retries) options = options with { Retries = retries };
        if (setup.RetryDelays is { } delays) options = options with { RetryDelays = delays };
        if (setup.Layout is { } layout) options = options with { Structure = StructureOf(layout, setup.CustomFolder) };
        if (setup.Within is { } within) options = options with { Structure = options.Structure.Within(within) };
        if (setup.PerTarget is { } per)
            options = options with { StructureOf = t => per.TryGetValue(olds.IndexOf(t), out var s) ? StructureOf(s.Layout, s.Custom) : options.Structure };
        return options;
    }

    public Task<Shown> ShowAsync(TargetRef target)
    {
        var t = _engine.GetSnapshot().Targets.Single(x => x.Id == ((Old.Target)target.Handle).Id);
        return Task.FromResult(new Shown(t.FilesDone, t.BytesDone, t.FilesTotal, t.BytesTotal, t.FilesRecopying, t.FilesFailed, t.FilesCancelled, t.FilesRecopied,
            t.ProgressDone, t.ProgressTotal, t.Percent, t.BytesRemaining, t.FreeBytes, t.FreeAfter, t.FilesNoRoom, t.IsPaused, t.IsConnected, t.Alias,
            t.BytesPerSecond, t.CurrentBytesPerSecond, t.Elapsed, [.. t.Running.Select(r => (r.BytesWritten, r.Length))]));
    }

    public void SetLabels(TargetRef target, IReadOnlyDictionary<string, string> labels) => ((Old.Target)target.Handle).Labels = new Dictionary<string, string>(labels);

    public IReadOnlyList<Noted> ReadHistory(string dir) => [.. Old.DayHistory.Read(dir, DateOnly.FromDateTime(DateTime.Now))
        .Select(e => new Noted(e.Event.ToString(), e.Path, e.Size, e.IsRecopy, e.Reason, e.Session, e.Device, e.Labels))];

    public Saved? ReadJournal(string path) => Old.JournalSession.Read(path) is { } s
        ? new Saved(s.Targets.Sum(t => t.Delivered.Count), s.Targets.Sum(t => t.Pending.Count), s.Targets.Sum(t => t.Failed.Count),
            s.Targets.Sum(t => t.NoRoom?.Count ?? 0), s.Moves?.Count ?? 0, s.Unfinished) : null;

    public async Task<IJobUnderTest> RestoreAsync(string path)
    {
        await Task.Yield();
        return new Job(_engine.Restore(Old.JournalSession.Read(path)!)!);
    }

    public async Task<Preview> PreviewAsync(IReadOnlyList<string> paths, TargetRef target, CopySetup setup)
    {
        List<Old.Target> olds = [(Old.Target)target.Handle];
        var plan = Assert.Single(await Task.Run(() => _engine.PlanSync(paths, olds, OptionsOf(setup, olds))));
        return new Preview(plan.RefusedCode?.ToString(), [.. plan.Scopes.Order(StringComparer.Ordinal)], [.. plan.Delete.Select(d => d.Path).Order(StringComparer.Ordinal)],
            [.. plan.Move.Select(m => $"{m.From} > {m.To}")], [.. plan.Copy.Select(c => c.Path).Order(StringComparer.Ordinal)], plan.DeleteBytes);
    }

    public async Task RetryFailedAsync(TargetRef target)
    {
        await Task.Yield();
        Work(target).RetryFailed();
    }

    public async Task<IJobUnderTest> CloneAsync(TargetRef from, IReadOnlyList<TargetRef> to, CopySetup? setup = null)
    {
        await Task.Yield();
        List<Old.Target> olds = [.. to.Select(t => (Old.Target)t.Handle)];
        return new Job(_engine.Clone((Old.Target)from.Handle, olds, OptionsOf(setup ?? new CopySetup(), olds)));
    }

    public async ValueTask DisposeAsync()
    {
        await _engine.DisposeAsync();
        await _stop.CancelAsync();
        await _watching;
        _stop.Dispose();
    }

    private static Old.Structure StructureOf(Layout layout, string? custom) => layout switch
    {
        Layout.CustomFolder => Old.Structure.Custom(custom ?? ""),
        _ => new Old.Structure(Enum.Parse<Old.StructureMode>(layout.ToString())),
    };

    private sealed class Job : IJobUnderTest
    {
        private readonly Task<IReadOnlyList<Observed>> _events;
        private readonly Old.CopyJob _job;

        public Job(Old.CopyJob job)
        {
            _job = job;
            Completion = Map(job.Completion);
            _events = Collect(job);
        }

        public Task AddAsync(IReadOnlyList<string> paths)
        {
            _job.Add(paths);
            return Task.CompletedTask;
        }

        public void Cancel() => _job.Cancel();

        public Task<JobShown> ProgressAsync()
        {
            var p = _job.GetProgress();
            return Task.FromResult(new JobShown(p.Files, p.Bytes, p.Files - p.FilesPending - p.FilesRunning, p.BytesSettled, p.BytesWriting, p.IsPlanned, p.IsFinished, p.Percent));
        }

        public Task<Outcome> Completion { get; }

        public Task<IReadOnlyList<Observed>> EventsAsync() => _events;

        private static async Task<Outcome> Map(Task<Old.JobResult> completion)
        {
            var r = await completion.ConfigureAwait(false);
            return new Outcome(r.Completed, r.Skipped, r.Failed, r.Cancelled, r.NoRoom, r.SourcesRemoved, r.SourcesKept);
        }

        public static Observed Observe(Old.CopyEvent e) => e switch
        {
            Old.FileSkipped s => new Observed("FileSkipped", s.Code.ToString(), s.Transfer.SourcePath, s.Reason),
            Old.FileCompleted c => new Observed("FileCompleted", c.IsRecopy ? "Recopy" : null, c.Transfer.SourcePath, null),
            Old.FileFailed f => new Observed("FileFailed", f.Code.ToString(), f.Transfer.SourcePath, f.Reason),
            Old.FileRetrying r => new Observed("FileRetrying", r.Code.ToString(), r.Transfer.SourcePath, r.Reason),
            Old.FileRequeued q => new Observed("FileRequeued", q.Code.ToString(), q.Transfer.SourcePath, q.Reason),
            Old.ItemFailed i => new Observed("ItemFailed", i.Code.ToString(), i.Path, i.Reason),
            Old.FileDeleted d => new Observed("FileDeleted", null, d.Path, null),
            Old.FileMoved m => new Observed("FileMoved", null, m.To, m.From),
            Old.SourceRemoved r => new Observed("SourceRemoved", r.Recycled ? "Recycled" : "Deleted", r.Path, null),
            Old.SourceKept k => new Observed("SourceKept", k.Code.ToString(), k.Path, k.Reason),
            Old.FilesNoRoom n => new Observed("FilesNoRoom", n.Files.ToString(System.Globalization.CultureInfo.InvariantCulture), null, n.Bytes.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            Old.NoRoomRequeued n => new Observed("NoRoomRequeued", n.Auto ? "Auto" : "Manual", null, n.Files.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            Old.TargetDisconnected d => new Observed("TargetDisconnected", null, d.Root, null),
            Old.TargetReconnected r => new Observed("TargetReconnected", r.How.ToString(), r.NewRoot, null),
            Old.ReconnectAmbiguous a => new Observed("ReconnectAmbiguous", a.CandidateTargetIds.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), null, null),
            Old.SessionFound s => new Observed("SessionFound", s.SessionId.ToString(), null, null),
            _ => new Observed(e.GetType().Name, null, null, null),
        };

        private static async Task<IReadOnlyList<Observed>> Collect(Old.CopyJob job)
        {
            var seen = new List<Observed>();
            await foreach (var e in job.ReadEventsAsync().ConfigureAwait(false))
            {
                seen.Add(Observe(e));
            }
            return seen;
        }
    }

    private sealed class FixedFreeRam(long free) : Old.IMemoryProbe
    {
        public long? AvailableBytes() => free;
    }

    private sealed class Bin(Action<string> recycle) : Old.IRecycleBin
    {
        public void Recycle(string path) => recycle(path);
    }

    private sealed class Tapped(IoTap tap) : Old.IIoThrottle
    {
        public Task BeforeReadAsync(string path, int size) => tap.ReadAsync(path);

        public Task BeforeWriteAsync(Old.Target target, int size) => tap.WriteAsync(target.Root);
    }

    /// <summary>El driver de serie con el espacio libre que diga la prueba.</summary>
    private sealed class SpaceDriver(string root, Func<string, long?> free) : Old.ITargetDriver
    {
        private readonly Old.FileSystemTargetDriver _inner = new(root);
        public string Root => _inner.Root;
        public Old.TargetDriverCapabilities Capabilities => _inner.Capabilities;
        public bool RootExists() => _inner.RootExists();
        public bool Responds() => _inner.Responds();
        public long? FreeSpace() => free(root);
        public IReadOnlyList<Old.TargetFileStat?> Stat(IReadOnlyList<string> paths) => _inner.Stat(paths);
        public Old.ITargetPart OpenPart(Old.TargetPartRequest request, Action<string>? abandoned = null) => _inner.OpenPart(request, abandoned);
        public bool DeletePart(string path) => _inner.DeletePart(path);
        public Guid? ReadMarker() => _inner.ReadMarker();
        public void WriteMarker(Guid sessionId) => _inner.WriteMarker(sessionId);
        public void DeleteMarker() => _inner.DeleteMarker();
    }

    private sealed class Unpluggable(Func<string, bool> unplugged) : Old.IDeviceProbe
    {
        public bool RootExists(Old.Target target) => !unplugged(target.Root) && Old.FileSystemDeviceProbe.Instance.RootExists(target);

        public bool Responds(Old.Target target) => !unplugged(target.Root) && Old.FileSystemDeviceProbe.Instance.Responds(target);
    }

    private sealed class MappedVolume(Func<string, string> of) : Old.IVolumeResolver, Old.IVolumeMap
    {
        public Old.IVolumeMap Snapshot() => this;

        public string VolumeOf(string fullPath) => of(fullPath);
    }

    private sealed class FixedVolume(string root) : Old.IVolumeResolver, Old.IVolumeMap
    {
        public Old.IVolumeMap Snapshot() => this;

        public string VolumeOf(string fullPath) => root;
    }
}
