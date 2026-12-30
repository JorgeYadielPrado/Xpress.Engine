using System.Collections.Concurrent;

namespace Xpress.Engine.Copy.Tests.Phones;

/// <summary>Lo que repiten las pruebas de celulares.</summary>
internal static class PhoneKit
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    public static CancellationToken Ct => TestContext.Current.CancellationToken;
    public const int Chunk = 64 * 1024;

    /// <summary>Trozos pequeños, para poder cortar a mitad de un fichero.</summary>
    public static TargetConfig Small => new() { Isolated = new IsolatedRead(Chunk, 4 * Chunk) };

    public static CopyEngine NewEngine(TimeSpan? stall = null, TimeSpan? probe = null) => CopyEngine.Create(new EngineOptions
    {
        SharedChunk = Chunk,
        StallTimeout = stall ?? TimeSpan.FromSeconds(30),
        Timings = new EngineTimings
        {
            TargetWatchEvery = TimeSpan.FromMilliseconds(50),
            DeviceProbeWindow = TimeSpan.FromMilliseconds(100),
            DeviceProbeEvery = TimeSpan.FromMilliseconds(20),
            ProbeTimeout = probe ?? TimeSpan.FromSeconds(2),
            ProbeBackoff = TimeSpan.FromMilliseconds(100),
            BusyPause = TimeSpan.FromMilliseconds(100),
            SourceProbeEvery = TimeSpan.FromMilliseconds(50),
        },
    });

    public static string Show(TempDir src, int files, int size)
    {
        for (var i = 0; i < files; i++)
        {
            src.File($"Show/{(i % 2 == 0 ? "" : "Extras/")}e{i}.bin", size + i * 1000, seed: i);
        }

        return Path.Combine(src.Path, "Show");
    }

    /// <summary>Lo del origen está en el celular, byte a byte, y no hay nada más.</summary>
    public static void SameTree(string show, IReadOnlyDictionary<string, byte[]> phone)
    {
        var expected = Directory.EnumerateFiles(show, "*", SearchOption.AllDirectories)
            .ToDictionary(f => "Show/" + Path.GetRelativePath(show, f).Replace('\\', '/'), File.ReadAllBytes);
        Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), phone.Keys.Order(StringComparer.Ordinal));
        foreach (var (path, data) in expected)
        {
            Assert.True(data.AsSpan().SequenceEqual(phone[path]), path);
        }
    }

    public static bool HasPartials(IReadOnlyDictionary<string, byte[]> phone) => phone.Keys.Any(k => k.EndsWith(".xpart", StringComparison.Ordinal));

    public static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + Limit;
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No se cumplió: {what}");
            await Task.Delay(10, Ct);
        }
    }

    public static Task UntilAsync(Func<bool> condition, string what) => UntilAsync(() => Task.FromResult(condition()), what);

    public static Task<JobResult> Ends(this CopyJob job) => job.Completion.WaitAsync(Limit, Ct);

    /// <summary>Apunta los eventos del motor mientras vive.</summary>
    public static ConcurrentQueue<CopyEvent> Log(CopyEngine engine)
    {
        var log = new ConcurrentQueue<CopyEvent>();
        var events = engine.Events.GetAsyncEnumerator(Ct);
        var next = events.MoveNextAsync().AsTask();   // apuntado ya, antes de volver
        _ = Task.Run(async () =>
        {
            for (; await next; next = events.MoveNextAsync().AsTask())
            {
                log.Enqueue(events.Current);
            }
        }, Ct);
        return log;
    }
}
