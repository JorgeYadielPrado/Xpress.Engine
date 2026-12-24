namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>
/// Todo falla a la vez y al azar: errores raros al leer y al escribir, discos que se cuelgan, se van y vuelven, el origen que desaparece y
/// poca RAM. La tirada termina siempre; lo que no llegó está dicho, y al reintentarlo queda todo. Con semilla, para repetir un fallo.
/// Que se caiga el proceso lo prueba <see cref="CrashTests"/>.
/// </summary>
public sealed class EverythingFailsTests
{
    private const int _files = 40;
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public async Task It_always_ends_and_says_what_is_missing(int seed)
    {
        var random = new Random(seed);
        using var src = new TempDir("src");
        var dirs = Enumerable.Range(0, 4).Select(i => new TempDir($"dst{i}")).ToList();
        try
        {
            for (var i = 0; i < _files; i++)
            {
                src.File($"Show/{i:00}.bin", i % 3 == 0 ? 1_200_000 + i : 60_000 + i, seed: seed * 100 + i);
            }

            var show = Path.Combine(src.Path, "Show");
            var faults = new Faults(seed, src.Path);
            await using var engine = CopyEngine.Create(new EngineOptions
            {
                StallTimeout = TimeSpan.FromMilliseconds(400),
                SharedChunk = 64 * 1024,
                Memory = new MemoryOptions { SharedRam = 1024 * 1024 },
                Timings = new EngineTimings
                {
                    DeviceProbeWindow = TimeSpan.FromMilliseconds(20),
                    ProbeTimeout = TimeSpan.FromMilliseconds(200),
                    ProbeBackoff = TimeSpan.FromMilliseconds(200),
                    SourceProbeEvery = TimeSpan.FromMilliseconds(100),
                },
            }, new EngineServices { Throttle = faults, Devices = faults, Volumes = new OneVolume(src.Path) });
            var targets = new List<CopyTarget>();
            for (var i = 0; i < dirs.Count; i++)
            {
                var target = await engine.AddTargetAsync(dirs[i].Path, new TargetConfig { Read = i >= 2 ? ReadMode.Isolated : ReadMode.Shared });
                faults.Roots[target.Id] = dirs[i].Path;
                targets.Add(target);
            }

            faults.On = true;
            var job = engine.Copy([show], targets, new CopyOptions { Retries = 1, RetryDelays = [TimeSpan.FromMilliseconds(20)] });
            for (var step = 0; step < 40; step++)
            {
                await Task.Delay(random.Next(20, 120), Ct);
                var root = random.Next(4) == 0 ? src.Path : dirs[random.Next(dirs.Count)].Path;
                if (random.Next(2) == 0)
                {
                    faults.Away[root] = true;
                }
                else
                {
                    faults.Away.TryRemove(root, out _);
                }
            }
            faults.Away.Clear();
            faults.On = false;

            var result = await job.Completion.WaitAsync(_timeout, Ct);
            Assert.Equal(_files * dirs.Count, result.Completed + result.Skipped + result.Failed);
            Assert.Equal(0, result.Cancelled + result.NoRoom);

            TestContext.Current.TestOutputHelper?.WriteLine($"{result}");
            // Con su nombre final, entero. Lo que se dio por fallido se reintenta, y ya no falta nada.
            foreach (var dir in dirs)
            {
                foreach (var file in Assertions.Files(dir.Path).Where(f => f.EndsWith(".bin", StringComparison.Ordinal)))
                {
                    Assertions.SameFile(Path.Combine(src.Path, file), Path.Combine(dir.Path, file));
                }
            }

            foreach (var target in targets)
            {
                if (await target.RetryFailedAsync() is { } again)
                {
                    await again.Completion.WaitAsync(_timeout, Ct);
                }
            }

            await UntilAsync(async () =>
            {
                foreach (var target in targets)
                {
                    if ((await target.InventoryAsync()).Files != _files || (await target.WorkAsync()).Any(w => w.State != WorkState.Done))
                    {
                        return false;
                    }
                }

                return true;
            }, "queda todo");
            foreach (var dir in dirs)
            {
                Assertions.SameTree(show, Path.Combine(dir.Path, "Show"));
                Assertions.NoPartials(dir.Path);
            }
            await UntilAsync(async () => (await engine.SnapshotAsync()).RamInUse == 0, "suelta la RAM");
        }
        finally
        {
            foreach (var dir in dirs)
            {
                dir.Dispose();
            }
        }
    }

    private sealed class OneVolume(string root) : IVolumes { public string RootOf(string fullPath) => root; }

    private sealed class Faults(int seed, string source) : IIoThrottle, IDeviceProbe
    {
        private readonly Random _random = new(seed);
        public volatile bool On;
        public System.Collections.Concurrent.ConcurrentDictionary<string, bool> Away { get; } = new();
        public System.Collections.Concurrent.ConcurrentDictionary<TargetId, string> Roots { get; } = new();

        public Task BeforeReadAsync(string path, int size) => MayFail(source);
        public Task BeforeWriteAsync(TargetId target, int size) => MayFail(Roots[target]);

        private Task MayFail(string root)
        {
            if (Away.ContainsKey(root))
            {
                throw new IOException("no está");
            }

            if (!On)
            {
                return Task.CompletedTask;
            }

            int n;
            lock (_random)
            {
                n = _random.Next(150);
            }

            return n switch
            {
                0 => throw new IOException("raro"),
                1 => throw new InvalidOperationException("más raro"),
                2 => throw new UnauthorizedAccessException("sin permiso"),
                3 => Task.Delay(1_000),        // se cuelga, y contesta tarde
                < 40 => Task.Delay(n),
                _ => Task.CompletedTask,
            };
        }

        public bool RootExists(string root) => !Away.ContainsKey(root) && Disks.Presence.RootExists(root);
        public bool Responds(string root) => !Away.ContainsKey(root) && Disks.Presence.Responds(root);
        public long? FreeSpace(string root) => Away.ContainsKey(root) ? null : Disks.Presence.FreeSpace(root);
    }

    private static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + _timeout;
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, "No llegó: " + what);
            await Task.Delay(20, Ct);
        }
    }
}
