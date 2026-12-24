namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>Un disco comparte la lectura y una memoria copia por su cuenta, mientras el cliente no diga otra cosa.</summary>
public sealed class DeviceKindTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DeviceData _memory = new() { Kind = DeviceKind.Memory };

    private sealed class Reads : IIoThrottle
    {
        private int _count;
        public int Count => Volatile.Read(ref _count);
        public Func<Task> BeforeWrite { get; init; } = () => Task.CompletedTask;
        public Task BeforeReadAsync(string path, int size)
        {
            Interlocked.Increment(ref _count);
            return Task.CompletedTask;
        }
        public Task BeforeWriteAsync(TargetId target, int size) => BeforeWrite();
    }

    // 7 MB: el lector compartido lo lee de una vez para todos; cada aislado, en 4 trozos suyos.
    [Theory]
    [InlineData(null, 1 + 4)]
    [InlineData(ReadMode.Shared, 1)]
    [InlineData(ReadMode.Isolated, 4 + 4)]
    internal async Task A_memory_copies_by_itself_unless_told_otherwise(ReadMode? read, int reads)
    {
        using var src = new TempDir("src");
        using var disk = new TempDir("disk");
        using var usb = new TempDir("usb");
        var file = src.File("a.bin", 7L * 1024 * 1024);
        var tap = new Reads();
        await using var engine = CopyEngine.Create(null, new EngineServices { Throttle = tap });
        CopyTarget[] targets =
        [
            await engine.AddTargetAsync(disk.Path, new TargetConfig { Read = read }),
            await engine.AddTargetAsync(usb.Path, new TargetConfig { Read = read }, _memory),
        ];
        Assert.Equal(2, (await engine.Copy([file], targets).Completion.WaitAsync(_timeout, Ct)).Completed);
        Assert.Equal(reads, tap.Count);
        Assertions.SameFile(file, Path.Combine(usb.Path, "a.bin"));
    }

    // Al seguir otro día sigue siendo una memoria.
    [Fact]
    public async Task A_saved_session_remembers_what_it_is()
    {
        using var src = new TempDir("src");
        using var usb = new TempDir("usb");
        using var state = new TempDir("state");
        var path = Path.Combine(state.Path, "session.json");
        var file = src.File("a.bin", 7L * 1024 * 1024);
        var stuck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using (var engine = CopyEngine.Create(new EngineOptions { JournalPath = path }, new EngineServices { Throttle = new Reads { BeforeWrite = () => stuck.Task } }))
        {
            var target = await engine.AddTargetAsync(usb.Path, null, _memory);
            _ = engine.Copy([file], [target]);
            var limit = DateTime.UtcNow + _timeout;
            while (SavedSession.Read(path) is not { Unfinished: true } && DateTime.UtcNow < limit)
            {
                await Task.Delay(20, Ct);
            }
        }
        stuck.SetResult();
        var saved = Assert.Single(SavedSession.Read(path)!.Targets);
        Assert.Equal((DeviceKind.Memory, ReadMode.Isolated), (saved.Kind, saved.Config.Read));
    }
}
