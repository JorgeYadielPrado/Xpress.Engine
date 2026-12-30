namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>El motor, detrás del vocabulario de los escenarios.</summary>
internal sealed class EngineUnderTest : IEngineUnderTest
{
    private readonly CopyEngine _engine;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<TargetId, string> _roots = new();

    public EngineUnderTest(EngineSetup setup)
    {
        var services = new EngineServices
        {
            Volumes = setup.VolumeOf is { } of ? new MappedVolume(of) : setup.VolumeRoot is { } root ? new FixedVolume(root) : null,
            Memory = setup.Memory?.FreeRam is { } free ? new FixedFreeRam(free) : null,
            RecycleBin = setup.RecycleBin is { } bin ? new Bin(bin) : null,
            Throttle = setup.Tap is { } tap ? new Tapped(tap, id => _roots.GetValueOrDefault(id, "")) : null,
            Devices = setup.Unplugged is null && setup.FreeSpace is null ? null : new Simulated(setup.Unplugged ?? (_ => false), setup.FreeSpace ?? Disks.Presence.FreeSpace),
        };
        var options = new EngineOptions { CopyEmptyFiles = setup.CopyEmptyFiles };
        if (setup.SharedChunk is { } chunk)
        {
            options = options with { SharedChunk = chunk };
        }

        if (setup.PlanBatch is { } batch)
        {
            options = options with { PlanBatch = batch };
        }

        if (setup.StallTimeout is { } stall)
        {
            options = options with { StallTimeout = stall };
        }

        if (setup.SourceProbeEvery is { } every)
        {
            options = options with { Timings = options.Timings with { SourceProbeEvery = every } };
        }

        if (setup.SlowAfter is { } slow)
        {
            options = options with { Timings = options.Timings with { SlowAfter = slow } };
        }

        if (setup.DeviceProbeWindow is { } window)
        {
            options = options with { Timings = options.Timings with { DeviceProbeWindow = window } };
        }

        if (setup.JournalPath is { } journal)
        {
            options = options with { JournalPath = journal, Timings = options.Timings with { JournalDelay = TimeSpan.FromMilliseconds(1) } };
        }

        if (setup.HistoryDir is { } history)
        {
            options = options with { HistoryDir = history };
        }

        if (setup.FreeSpaceInterval is { } interval)
        {
            options = options with { Timings = options.Timings with { FreeSpaceInterval = interval } };
        }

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
        get
        {
            lock (_started)
            {
                return [.. _seen];
            }
        }
    }
    private readonly Task _watching;

    public IReadOnlyList<string> Started
    {
        get
        {
            lock (_started)
            {
                return [.. _started];
            }
        }
    }

    /// <summary>Se suscribe al momento (antes del primer await) y anota cada fichero que empieza.</summary>
    private async Task WatchAsync()
    {
        await foreach (var e in _engine.Events.ConfigureAwait(false))
        {
            lock (_started)
            {
                if (e is FileStarted s)
                {
                    _started.Add(s.Transfer.DestinationPath);
                }

                _seen.Add(Job.Observe(e));
            }
        }
    }

    public async Task<IReadOnlyList<WorkRow>> WorkAsync(TargetRef target) =>
        [.. (await ((CopyTarget)target.Handle).WorkAsync()).Select(w => new WorkRow(w.Id, w.Path, w.State.ToString(), w.First))];

    public Task<int> WorkCountAsync(TargetRef target) => ((CopyTarget)target.Handle).WorkCountAsync();

    public async Task<IReadOnlyList<WorkRow>> NoRoomAsync(TargetRef target) =>
        [.. (await ((CopyTarget)target.Handle).NoRoom.ItemsAsync()).Select(n => new WorkRow(n.Id, n.Path, "NoRoom", false))];

    public async Task<IJobUnderTest?> RequeueNoRoomAsync(TargetRef target, string? onlyPath = null)
    {
        var handle = (CopyTarget)target.Handle;
        var only = onlyPath is null ? null : (await handle.NoRoom.ItemsAsync()).Where(i => i.Path == onlyPath).Select(i => i.Id);
        return await handle.NoRoom.RequeueAsync(only) is { } job ? new Job(job) : null;
    }

    public Task<int> ClearNoRoomAsync(TargetRef target) => ((CopyTarget)target.Handle).NoRoom.ClearAsync();

    public Task<bool> CopyFirstAsync(TargetRef target, object id) => ((CopyTarget)target.Handle).CopyFirstAsync((TransferId)id);

    public Task<int> RemoveFromWorkAsync(TargetRef target, IReadOnlyList<object> ids) =>
        ((CopyTarget)target.Handle).RemoveFromWorkAsync([.. ids.Cast<TransferId>()]);

    public Task<bool> CancelFileAsync(TargetRef target, object id) => _engine.CancelFileAsync((TransferId)id);

    public void PauseReader(string volume) => _engine.Reader(volume).Pause();

    public void ResumeReader(string volume) => _engine.Reader(volume).Resume();

    public Task<int> CancelReaderAsync(string volume) => _engine.Reader(volume).CancelAsync();

    public void SetParallel(string volume, int parallel) => _engine.Reader(volume).SetParallel(parallel);

    public async Task<(int Files, string Folder)?> AddHelperAsync(string volume, string folder)
    {
        try
        {
            var added = await _engine.Reader(volume).AddHelperAsync(folder);
            return (added.Files, added.Helper.Folder);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or DirectoryNotFoundException) { return null; }
    }

    public async Task<Switching> SwitchAsync(string volume, string folder)
    {
        try
        {
            var done = await _engine.Reader(volume).SwitchToAsync(folder);
            return new Switching(done.Switched, done.Files, done.FromFolder, done.ToFolder, done.Missing);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or DirectoryNotFoundException) { return new Switching(false, 0, null, null, []); }
    }

    /// <summary>La foto entera.</summary>
    public Task<EngineSnapshot> SnapshotAsync() => _engine.SnapshotAsync();

    public void SetPriority(TargetRef target, int priority) => ((CopyTarget)target.Handle).SetPriority(priority);

    public long RamInUse => _engine.Memory.InUse;

    public long NativeLiveBytes => _engine.Memory.NativeLiveBytes;

    public async Task<TargetRef> AddTargetAsync(string root, TargetSetup? setup = null)
    {
        setup ??= new TargetSetup();
        var config = new TargetConfig
        {
            Read = setup.Isolated ? ReadMode.Isolated : ReadMode.Shared,
            SmallFiles = setup.SmallFilesShared ? SmallFileCopy.Shared : SmallFileCopy.Direct,
            SessionMarker = !setup.NoSessionMarker,
            AutoRequeueNoRoom = !setup.ManualNoRoom,
            KeepNoRoom = !setup.DropNoRoom,
            WriteMode = setup.Unbuffered ? WriteMode.Unbuffered : WriteMode.Buffered,
        };
        if (setup.IsolatedRead is { } own)
        {
            config = config with { Isolated = new IsolatedRead(own.Chunk, own.Ram) };
        }

        if (setup.SmallFileLimit is { } limit)
        {
            config = config with { SmallFileLimit = limit };
        }

        var identity = setup.Identity is { } pairs ? DeviceIdentity.Of([.. pairs.Select(p => (p.Key, (string?)p.Value))]) : DeviceIdentity.Empty;
        var id = await _engine.AddTargetAsync(root, config, new DeviceData { Identity = identity });
        _roots[id.Id] = root;
        return new TargetRef(id, root);
    }

    public void Pause(TargetRef target, bool atNextFile = false) => ((CopyTarget)target.Handle).Pause(atNextFile ? PauseAt.NextFile : PauseAt.Now);

    public void Resume(TargetRef target) => ((CopyTarget)target.Handle).Resume();

    public void PauseAll() => _engine.PauseAll();

    public void ResumeAll() => _engine.ResumeAll();

    public Task<bool> IsPausedAsync(TargetRef? target = null) => target is null ? _engine.IsPausedAsync() : ((CopyTarget)target.Handle).IsPausedAsync();

    public void Cancel(TargetRef target) => ((CopyTarget)target.Handle).Cancel();

    public Task<int> ForgetDeliveredAsync(TargetRef target, IReadOnlyList<string> paths) => ((CopyTarget)target.Handle).ForgetDeliveredAsync(paths);

    public Task<IReadOnlyList<string>> DeliveredAsync(TargetRef target) => ((CopyTarget)target.Handle).DeliveredAsync();

    public Task<bool> IsConnectedAsync(TargetRef target) => ((CopyTarget)target.Handle).IsConnectedAsync();

    public Task ReconnectAsync(TargetRef target, string root) => ((CopyTarget)target.Handle).ReconnectAsync(root);

    public Task<Guid> ResetSessionAsync(TargetRef target) => ((CopyTarget)target.Handle).ResetSessionAsync();

    public async Task<IReadOnlyList<object>> TargetsAsync() => [.. (await _engine.TargetsAsync()).Cast<object>()];

    public void SetAlias(TargetRef target, string? alias) => ((CopyTarget)target.Handle).SetAlias(alias);

    public Task<string?> AliasAsync(TargetRef target) => ((CopyTarget)target.Handle).AliasAsync();

    public async Task<Guid> SessionAsync(TargetRef target) => await ((CopyTarget)target.Handle).SessionAsync() ?? Guid.Empty;

    public IJobUnderTest Copy(IReadOnlyList<string> paths, IReadOnlyList<TargetRef> targets, CopySetup? setup = null)
    {
        setup ??= new CopySetup();
        var ids = targets.Select(t => (CopyTarget)t.Handle).ToList();
        return new Job(_engine.Copy(paths, ids, OptionsOf(setup, ids)));
    }

    private static CopyOptions OptionsOf(CopySetup setup, List<CopyTarget> ids)
    {
        var options = new CopyOptions { OnlyFiles = setup.OnlyFiles };
        options = options with { Mode = (CopyMode)(int)setup.Mode };
        options = options with { Repeats = (RepeatedFiles)(int)setup.Repeats, Conflicts = (PathConflicts)(int)setup.Conflicts };
        if (setup.SkipIdentical is { } skip)
        {
            options = options with { SkipIdentical = skip };
        }

        if (setup.Move)
        {
            options = options with { Move = new MoveOptions { Removal = setup.Recycle ? SourceRemoval.Recycle : SourceRemoval.Delete } };
        }

        if (setup.Retries is { } retries)
        {
            options = options with { Retries = retries };
        }

        if (setup.RetryDelays is { } delays)
        {
            options = options with { RetryDelays = delays };
        }

        if (setup.Layout is { } layout)
        {
            options = options with { Structure = StructureOf(layout, setup.CustomFolder) };
        }

        if (setup.Within is { } within)
        {
            options = options with { Structure = options.Structure.Within(within) };
        }

        if (setup.PerTarget is { } per)
        {
            options = options with { StructureOf = t => per.TryGetValue(ids.FindIndex(i => i.Id == t), out var s) ? StructureOf(s.Layout, s.Custom) : null };
        }

        return options;
    }

    public async Task<Shown> ShowAsync(TargetRef target)
    {
        var t = (await _engine.SnapshotAsync()).Targets.Single(x => x.Id == ((CopyTarget)target.Handle).Id);
        return new Shown(t.Files.FilesDone, t.Files.BytesDone, t.Files.FilesTotal, t.Files.BytesTotal, t.Files.FilesReplacing, t.FilesFailed, t.Endings.Cancelled, t.Endings.Recopied,
            t.ProgressDone, t.ProgressTotal, t.Percent, t.BytesRemaining, t.FreeNow, t.FreeAfter, t.Room.NoRoomFiles, t.IsPaused, t.IsConnected, t.Alias,
            t.Speed.Average, t.Speed.Current, t.Speed.Working, [.. t.Running.Select(r => (r.Written, r.Length))]);
    }

    public void SetLabels(TargetRef target, IReadOnlyDictionary<string, string> labels) => ((CopyTarget)target.Handle).SetLabels(labels);

    public IReadOnlyList<Noted> ReadHistory(string dir) => [.. DayHistory.Read(dir, DateOnly.FromDateTime(DateTime.Now))
        .Select(e => new Noted(e.Event.ToString(), e.Path, e.Size, e.IsRecopy, e.Reason, e.Session, e.Device, e.Labels))];

    public Saved? ReadJournal(string path) => SavedSession.Read(path) is { } s
        ? new Saved(s.Targets.Sum(t => t.Delivered.Count), s.Targets.Sum(t => t.Pending.Count), s.Targets.Sum(t => t.Failed.Count),
            s.Targets.Sum(t => t.NoRoom.Count), s.Moves.Count, s.Unfinished) : null;

    public async Task<IJobUnderTest> RestoreAsync(string path)
    {
        var job = (await _engine.RestoreAsync(SavedSession.Read(path)!))[0];   // sus escenarios no dejan nada sin recorrer
        await NoteRootsAsync();
        return new Job(job);
    }

    private async Task NoteRootsAsync()
    {
        foreach (var target in (await _engine.SessionAsync())?.Targets ?? [])
        {
            foreach (var t in await _engine.TargetsAsync())
            {
                if (await t.SessionAsync() == target.Session)
                {
                    _roots[t.Id] = target.Root;
                }
            }
        }
    }

    public async Task<Preview> PreviewAsync(IReadOnlyList<string> paths, TargetRef target, CopySetup setup)
    {
        List<CopyTarget> ids = [(CopyTarget)target.Handle];
        var plan = Assert.Single(await _engine.Preview.PlanSyncAsync(paths, ids, OptionsOf(setup, ids)));
        return new Preview(plan.Refused?.ToString(), [.. plan.Scopes.Order(StringComparer.Ordinal)], [.. plan.Delete.Select(d => d.Path).Order(StringComparer.Ordinal)],
            [.. plan.Move.Select(m => $"{m.From} > {m.To}")], [.. plan.Copy.Select(c => c.Path).Order(StringComparer.Ordinal)], plan.DeleteBytes);
    }

    public Task RetryFailedAsync(TargetRef target) => ((CopyTarget)target.Handle).RetryFailedAsync();

    public async Task<IJobUnderTest> CloneAsync(TargetRef from, IReadOnlyList<TargetRef> to, CopySetup? setup = null)
    {
        List<CopyTarget> ids = [.. to.Select(t => (CopyTarget)t.Handle)];
        return new Job(await _engine.CloneAsync((CopyTarget)from.Handle, ids, OptionsOf(setup ?? new CopySetup(), ids)));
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

        public async Task<JobShown> ProgressAsync()
        {
            var p = await _job.ProgressAsync();
            return new JobShown(p.Files, p.Bytes, p.FilesSettled, p.BytesSettled, p.Writing, p.IsPlanned, p.IsFinished, p.Percent);
        }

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
            FileCompleted c => new Observed("FileCompleted", c.IsRecopy ? "Recopy" : null, c.Transfer.SourcePath, null),
            FileFailed f => new Observed("FileFailed", f.Code.ToString(), f.Transfer.SourcePath, f.Reason),
            FileRetrying r => new Observed("FileRetrying", r.Code.ToString(), r.Transfer.SourcePath, r.Reason),
            FileRequeued q => new Observed("FileRequeued", q.Code.ToString(), q.Transfer.SourcePath, q.Reason),
            ItemFailed i => new Observed("ItemFailed", i.Code.ToString(), i.Path, i.Reason),
            FileDeleted d => new Observed("FileDeleted", null, d.Path, null),
            FileMoved m => new Observed("FileMoved", null, m.To, m.From),
            SourceRemoved r => new Observed("SourceRemoved", r.Recycled ? "Recycled" : "Deleted", r.Path, null),
            SourceKept k => new Observed("SourceKept", k.Code.ToString(), k.Path, k.Reason),
            FilesNoRoom n => new Observed("FilesNoRoom", n.Files.ToString(System.Globalization.CultureInfo.InvariantCulture), null, n.Bytes.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            FilesLeftOut n => new Observed("FilesLeftOut", n.Files.ToString(System.Globalization.CultureInfo.InvariantCulture), null, n.Bytes.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            NoRoomRequeued n => new Observed("NoRoomRequeued", n.Auto ? "Auto" : "Manual", null, n.Files.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            TargetDisconnected d => new Observed("TargetDisconnected", null, d.Root, null),
            TargetReconnected r => new Observed("TargetReconnected", r.How.ToString(), r.NewRoot, null),
            ReconnectAmbiguous a => new Observed("ReconnectAmbiguous", a.Candidates.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), null, null),
            SourceAvailability s => new Observed("SourceAvailability", s.IsAway ? "Away" : "Back", s.Volume, null),
            TargetSlow s => new Observed("TargetSlow", s.IsSlow ? "Slow" : "Responds", null, null),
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
        public Task BeforeReadAsync(string path, int size) => tap.ReadAsync(path);

        public Task BeforeWriteAsync(TargetId target, int size) => tap.WriteAsync(rootOf(target));

        public void BeforeSecure(string destination) => tap.BeforeSecure?.Invoke(destination);
    }

    private sealed class Simulated(Func<string, bool> unplugged, Func<string, long?> freeSpace) : IDeviceProbe
    {
        public long? FreeSpace(string root) => freeSpace(root);

        public bool RootExists(string root) => !unplugged(root) && Disks.Presence.RootExists(root);

        public bool Responds(string root) => !unplugged(root) && Disks.Presence.Responds(root);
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
