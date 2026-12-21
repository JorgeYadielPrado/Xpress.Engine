using Old = Xpress.Engine.Copy;

namespace Xpress.Engine.Copy.Next.Tests.Oracle;

/// <summary>El motor viejo (<c>Xpress.Engine.Copy</c>) detrás del arnés: el comportamiento de referencia.</summary>
internal sealed class OldEngine : IEngineUnderTest
{
    private readonly Old.CopyEngine _engine;

    public OldEngine(EngineSetup setup)
    {
        var services = setup.VolumeRoot is { } root ? new Old.EngineServices { VolumeResolver = new FixedVolume(root) } : null;
        _engine = Old.CopyEngine.Create(new Old.EngineOptions { CopyEmptyFiles = setup.CopyEmptyFiles }, services);
    }

    public string Name => "old";

    public Task<TargetRef> AddTargetAsync(string root, TargetSetup? setup = null)
    {
        setup ??= new TargetSetup();
        var config = new Old.TargetConfig
        {
            Read = setup.Isolated ? Old.Read.Isolated() : Old.Read.Shared(),
            SmallFiles = setup.SmallFilesShared ? Old.SmallFileCopy.Shared : Old.SmallFileCopy.Direct,
        };
        if (setup.SmallFileLimit is { } limit) config = config with { SmallFileLimit = limit };
        return Task.FromResult(new TargetRef(_engine.AddTarget(root, config), root));
    }

    public Task<IReadOnlyList<string>> DeliveredAsync(TargetRef target) =>
        Task.FromResult<IReadOnlyList<string>>([.. ((Old.Target)target.Handle).GetDelivered().Select(d => d.RelativePath).Order(StringComparer.Ordinal)]);

    public IJobUnderTest Copy(IReadOnlyList<string> paths, IReadOnlyList<TargetRef> targets, CopySetup? setup = null)
    {
        setup ??= new CopySetup();
        var olds = targets.Select(t => (Old.Target)t.Handle).ToList();
        var options = new Old.CopyOptions { OnlyFiles = setup.OnlyFiles };
        if (setup.Layout is { } layout) options = options with { Structure = StructureOf(layout, setup.CustomFolder) };
        if (setup.PerTarget is { } per)
            options = options with { StructureOf = t => per.TryGetValue(olds.IndexOf(t), out var s) ? StructureOf(s.Layout, s.Custom) : options.Structure };
        return new Job(_engine.Copy(paths, olds, options));
    }

    public ValueTask DisposeAsync() => _engine.DisposeAsync();

    private static Old.Structure StructureOf(Layout layout, string? custom) => layout switch
    {
        Layout.CustomFolder => Old.Structure.Custom(custom ?? ""),
        _ => new Old.Structure(Enum.Parse<Old.StructureMode>(layout.ToString())),
    };

    private sealed class Job : IJobUnderTest
    {
        private readonly Task<IReadOnlyList<Observed>> _events;

        public Job(Old.CopyJob job)
        {
            Completion = Map(job.Completion);
            _events = Collect(job);
        }

        public Task<Outcome> Completion { get; }

        public Task<IReadOnlyList<Observed>> EventsAsync() => _events;

        private static async Task<Outcome> Map(Task<Old.JobResult> completion)
        {
            var r = await completion.ConfigureAwait(false);
            return new Outcome(r.Completed, r.Skipped, r.Failed, r.Cancelled);
        }

        private static async Task<IReadOnlyList<Observed>> Collect(Old.CopyJob job)
        {
            var seen = new List<Observed>();
            await foreach (var e in job.ReadEventsAsync().ConfigureAwait(false))
            {
                seen.Add(e switch
                {
                    Old.FileSkipped s => new Observed("FileSkipped", s.Code.ToString(), s.Transfer.SourcePath, s.Reason),
                    Old.FileCompleted c => new Observed("FileCompleted", null, c.Transfer.SourcePath, null),
                    Old.FileFailed f => new Observed("FileFailed", f.Code.ToString(), f.Transfer.SourcePath, f.Reason),
                    _ => new Observed(e.GetType().Name, null, null, null),
                });
            }
            return seen;
        }
    }

    private sealed class FixedVolume(string root) : Old.IVolumeResolver, Old.IVolumeMap
    {
        public Old.IVolumeMap Snapshot() => this;

        public string VolumeOf(string fullPath) => root;
    }
}
