using System.Globalization;
using System.Reflection;
using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// Seguir una tirada sin trampas: su progreso (<see cref="CopyJob.GetProgress"/>), sus eventos desde
/// que se creó (<see cref="CopyJob.ReadEventsAsync"/>) y la frase de cada evento
/// (<see cref="CopyEngine.Describe(CopyEvent)"/>).
/// </summary>
public sealed class JobProgressTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Progress_counts_every_file_on_every_target()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        src.File("Show/E01.mkv", 1000, seed: 1);
        src.File("Show/E02.mkv", 2000, seed: 2);
        src.File("Show/E03.mkv", 3000, seed: 3);

        await using var engine = CopyEngine.Create();
        var job = engine.Copy(Path.Combine(src.Path, "Show"), [a.Path, b.Path]);
        await job.Completion.WaitAsync(Timeout, Ct);

        var p = job.GetProgress();
        Assert.Equal(job.Id, p.JobId);
        Assert.Equal(6, p.Files);
        Assert.Equal(6, p.FilesCompleted);
        Assert.Equal(0, p.FilesPending + p.FilesRunning + p.FilesFailed + p.FilesSkipped + p.FilesCancelled);
        Assert.Equal(12_000, p.Bytes);
        Assert.Equal(12_000, p.BytesCompleted);
        Assert.Equal(12_000, p.BytesSettled);
        Assert.Equal(0, p.BytesWriting);
        Assert.True(p.IsPlanned);
        Assert.True(p.IsFinished);
        Assert.Equal(100, p.Percent);
    }

    [Fact]
    public async Task Progress_of_a_paused_target_stays_pending_and_cancelling_settles_it()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        src.File("Show/E01.mkv", 1000, seed: 1);
        src.File("Show/E02.mkv", 1000, seed: 2);

        await using var engine = CopyEngine.Create();
        engine.AddTarget(a.Path);
        var tb = engine.AddTarget(b.Path);
        tb.Pause();
        var job = engine.Copy(Path.Combine(src.Path, "Show"), [a.Path, b.Path]);

        var p = await Until(job, x => x.FilesCompleted == 2);
        Assert.Equal(4, p.Files);
        Assert.Equal(2, p.FilesPending);
        Assert.False(p.IsFinished);
        Assert.Equal(50, p.Percent);

        job.Cancel();
        await job.Completion.WaitAsync(Timeout, Ct);
        p = job.GetProgress();
        Assert.Equal(2, p.FilesCompleted);
        Assert.Equal(2, p.FilesCancelled);
        Assert.Equal(0, p.FilesPending);
        Assert.Equal(4000, p.BytesSettled);
        Assert.Equal(100, p.Percent);
    }

    [Fact]
    public async Task Two_jobs_at_once_keep_their_own_progress()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("One/a.bin", 1000, seed: 1);
        src.File("Two/b.bin", 2000, seed: 2);
        src.File("Two/c.bin", 3000, seed: 3);

        await using var engine = CopyEngine.Create();
        var one = engine.Copy(Path.Combine(src.Path, "One"), [dst.Path]);
        var two = engine.Copy(Path.Combine(src.Path, "Two"), [dst.Path]);
        await Task.WhenAll(one.Completion, two.Completion).WaitAsync(Timeout, Ct);

        Assert.Equal((1, 1000L), (one.GetProgress().FilesCompleted, one.GetProgress().Bytes));
        Assert.Equal((2, 5000L), (two.GetProgress().FilesCompleted, two.GetProgress().Bytes));
    }

    [Fact]
    public async Task Job_events_arrive_from_its_creation_even_when_read_late()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/E01.mkv", 1000, seed: 1);
        src.File("Show/E02.mkv", 1000, seed: 2);
        src.File("Other/x.bin", 1000, seed: 3);

        await using var engine = CopyEngine.Create();
        var job = engine.Copy(Path.Combine(src.Path, "Show"), [dst.Path]);
        var other = engine.Copy(Path.Combine(src.Path, "Other"), [dst.Path]);
        await Task.WhenAll(job.Completion, other.Completion).WaitAsync(Timeout, Ct);

        // Se lee cuando ya terminó: llega todo y la lectura acaba sola tras JobFinished.
        var events = new List<CopyEvent>();
        await foreach (var e in job.ReadEventsAsync(Ct).WithCancellation(Ct)) events.Add(e);

        Assert.Equal(2, events.OfType<FileCompleted>().Count());
        Assert.All(events, e => Assert.Equal(job.Id, EventHub.JobOf(e)));
        Assert.IsType<JobFinished>(events[^1]);
        Assert.All(events, e => Assert.NotEqual(default, e.At));
    }

    [Fact]
    public async Task Job_events_end_when_the_engine_closes()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/E01.mkv", 1000, seed: 1);

        var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);
        target.Pause();
        var job = engine.Copy(Path.Combine(src.Path, "Show"), [dst.Path]);
        await engine.DisposeAsync();

        var events = new List<CopyEvent>();
        await foreach (var e in job.ReadEventsAsync(Ct).WithCancellation(Ct)) events.Add(e);
        await job.Completion.WaitAsync(Timeout, Ct);
    }

    [Fact]
    public void Every_event_with_a_job_is_routed_to_it()
    {
        foreach (var type in EventTypes())
        {
            var hasJob = type.GetProperty("JobId") is not null || type.GetProperty("Transfer") is not null;
            var e = Sample(type);
            Assert.True(hasJob == EventHub.JobOf(e) is not null, $"{type.Name}: EventHub.JobOf no lo lleva a su tirada");
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("es")]
    public async Task Every_event_has_a_sentence(string? culture)
    {
        await using var engine = CopyEngine.Create(new EngineOptions { Culture = culture is null ? null : new CultureInfo(culture) });
        foreach (var type in EventTypes())
        {
            var text = engine.Describe(Sample(type));
            Assert.False(text == type.Name || text.StartsWith("Event_", StringComparison.Ordinal), $"{type.Name} no tiene frase");
            Assert.DoesNotContain("{", text);
        }
    }

    [Fact]
    public async Task Sentences_name_the_target_by_its_alias()
    {
        using var dst = new TempDir("dst");
        await using var engine = CopyEngine.Create(new EngineOptions { Culture = new CultureInfo("es") });
        var target = engine.AddTarget(dst.Path);
        target.Alias = "ANA";

        var text = engine.Describe(new FileCompleted(new TransferInfo(1, 1, target.Id, "/src/foto.jpg", "/dst/foto.jpg", 10)));

        Assert.Equal("foto.jpg copiado a ANA.", text);
    }

    private static async Task<JobProgress> Until(CopyJob job, Func<JobProgress, bool> done)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(Timeout);
        while (true)
        {
            var p = job.GetProgress();
            if (done(p)) return p;
            await Task.Delay(20, cts.Token);
        }
    }

    private static IEnumerable<Type> EventTypes() =>
        typeof(CopyEvent).Assembly.GetExportedTypes().Where(t => t.IsSubclassOf(typeof(CopyEvent)) && !t.IsAbstract);

    // Un evento de muestra con valores cualesquiera, para recorrerlos todos por reflexión.
    private static CopyEvent Sample(Type type)
    {
        var ctor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        var args = ctor.GetParameters().Select(p => Value(p.ParameterType)).ToArray();
        return (CopyEvent)ctor.Invoke(args);
    }

    private static object? Value(Type type) => type switch
    {
        _ when type == typeof(string) => "/x/file.bin",
        _ when type == typeof(TransferInfo) => new TransferInfo(1, 7, 1, "/src/file.bin", "/dst/file.bin", 10),
        _ when type == typeof(JobResult) => new JobResult(1, 0, 0, 0),
        _ when type == typeof(IReadOnlyList<int>) => new[] { 1, 2 },
        _ when type == typeof(long) => 7L,
        _ when type == typeof(int) => 1,
        _ when type == typeof(bool) => false,
        _ when type == typeof(Guid) => Guid.NewGuid(),
        _ when type == typeof(DateTime?) => (DateTime?)null,
        _ when type.IsEnum => Enum.GetValues(type).GetValue(0),
        _ => throw new InvalidOperationException("Falta un valor de muestra para " + type.Name),
    };
}
