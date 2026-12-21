namespace Xpress.Engine.Copy.Next.Tests.Oracle;

/// <summary>El motor nuevo (<c>Xpress.Engine.Copy.Next</c>) detrás del arnés.</summary>
internal sealed class NewEngine : IEngineUnderTest
{
    private readonly CopyEngine _engine;

    public NewEngine(EngineSetup setup)
    {
        var services = setup.VolumeRoot is { } root ? new EngineServices { Volumes = new FixedVolume(root) } : null;
        _engine = CopyEngine.Create(new EngineOptions { CopyEmptyFiles = setup.CopyEmptyFiles }, services);
    }

    public string Name => "new";

    public async Task<TargetRef> AddTargetAsync(string root, TargetSetup? setup = null)
    {
        setup ??= new TargetSetup();
        var config = new TargetConfig
        {
            Read = setup.Isolated ? ReadMode.Isolated : ReadMode.Shared,
            SmallFiles = setup.SmallFilesShared ? SmallFileCopy.Shared : SmallFileCopy.Direct,
        };
        if (setup.SmallFileLimit is { } limit) config = config with { SmallFileLimit = limit };
        return new TargetRef(await _engine.AddTargetAsync(root, config), root);
    }

    public Task<IReadOnlyList<string>> DeliveredAsync(TargetRef target) => _engine.DeliveredAsync((TargetId)target.Handle);

    public IJobUnderTest Copy(IReadOnlyList<string> paths, IReadOnlyList<TargetRef> targets, CopySetup? setup = null)
    {
        setup ??= new CopySetup();
        var ids = targets.Select(t => (TargetId)t.Handle).ToList();
        var options = new CopyOptions { OnlyFiles = setup.OnlyFiles };
        if (setup.Layout is { } layout) options = options with { Structure = StructureOf(layout, setup.CustomFolder) };
        if (setup.PerTarget is { } per)
            options = options with { StructureOf = t => per.TryGetValue(ids.IndexOf(t), out var s) ? StructureOf(s.Layout, s.Custom) : null };
        return new Job(_engine.Copy(paths, ids, options));
    }

    public ValueTask DisposeAsync() => _engine.DisposeAsync();

    private static Structure StructureOf(Layout layout, string? custom) => layout switch
    {
        Layout.CustomFolder => Structure.Custom(custom ?? ""),
        _ => new Structure(Enum.Parse<StructureMode>(layout.ToString())),
    };

    private sealed class Job : IJobUnderTest
    {
        private readonly Task<IReadOnlyList<Observed>> _events;

        public Job(CopyJob job)
        {
            Completion = Map(job.Completion);
            _events = Collect(job);
        }

        public Task<Outcome> Completion { get; }

        public Task<IReadOnlyList<Observed>> EventsAsync() => _events;

        private static async Task<Outcome> Map(Task<JobResult> completion)
        {
            var r = await completion.ConfigureAwait(false);
            return new Outcome(r.Completed, r.Skipped, r.Failed, r.Cancelled);
        }

        private static async Task<IReadOnlyList<Observed>> Collect(CopyJob job)
        {
            var seen = new List<Observed>();
            await foreach (var e in job.ReadEventsAsync().ConfigureAwait(false))
            {
                seen.Add(e switch
                {
                    FileSkipped s => new Observed("FileSkipped", s.Code.ToString(), s.Transfer.SourcePath, s.Reason),
                    FileCompleted c => new Observed("FileCompleted", null, c.Transfer.SourcePath, null),
                    FileFailed f => new Observed("FileFailed", f.Code.ToString(), f.Transfer.SourcePath, f.Reason),
                    _ => new Observed(e.GetType().Name, null, null, null),
                });
            }
            return seen;
        }
    }

    private sealed class FixedVolume(string root) : IVolumes
    {
        public string RootOf(string fullPath) => root;
    }
}
