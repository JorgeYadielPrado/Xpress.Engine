using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Observer.Tests;

/// <summary>Enterarse de lo que cambia en una carpeta de verdad.</summary>
public sealed class ObserverTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(20);

    /// <summary>Un observador y todo lo que ha contado.</summary>
    private sealed class Kit : IDisposable
    {
        private readonly List<Change> _all = [];
        private readonly Task _reading;

        public Kit(ObserverOptions? options = null)
        {
            Observer = new DiskObserver(options ?? new ObserverOptions { Ignores = name => name.EndsWith(".xpart", StringComparison.Ordinal) });
            _reading = Task.Run(async () =>
            {
                await foreach (var changes in Observer.ReadAsync())
                {
                    Batches++;
                    lock (_all)
                    {
                        _all.AddRange(changes);
                    }
                }
            });
        }

        public DiskObserver Observer { get; }
        public int Batches { get; private set; }

        public IReadOnlyList<Change> Take()
        {
            lock (_all)
            {
                List<Change> all = [.. _all];
                _all.Clear();
                return all;
            }
        }

        /// <summary>Espera a que se cuente algo así.</summary>
        public async Task<Change> SeesAsync(Func<Change, bool> what)
        {
            var until = DateTime.UtcNow + _limit;
            while (true)
            {
                lock (_all)
                {
                    if (_all.Find(c => what(c)) is { } seen)
                    {
                        return seen;
                    }
                }

                if (DateTime.UtcNow >= until)
                {
                    Assert.Fail($"No se contó. Se contó: {string.Join(", ", Take())}");
                }

                await Task.Delay(20, Ct);
            }
        }

        public void Dispose()
        {
            Observer.Dispose();
            Assert.True(_reading.Wait(_limit));   // quien lee termina
        }
    }

    [Fact]
    public async Task What_others_do_in_a_folder_is_told_and_what_is_ignored_is_not()
    {
        using var dir = new TempDir("dir");
        dir.File("a.bin", 10);
        dir.File("Dentro/x.bin", 10);
        using var kit = new Kit();
        using var watching = kit.Observer.Observe(dir.Path, deep: false);
        Assert.True(await watching.Started.WaitAsync(_limit, Ct));
        string At(string name) => Path.Combine(dir.Path, name);

        File.WriteAllText(At("b.bin"), "x");
        await kit.SeesAsync(c => c.Path == At("b.bin"));
        File.Move(At("b.bin"), At("c.bin"));
        await kit.SeesAsync(c => c.Path == At("c.bin"));
        await kit.SeesAsync(c => c.From == At("b.bin") || c is { Kind: ChangeKind.Gone } && c.Path == At("b.bin"));
        File.Delete(At("a.bin"));
        await kit.SeesAsync(c => c is { Kind: ChangeKind.Gone } && c.Path == At("a.bin"));
        Directory.CreateDirectory(At("Nueva"));
        await kit.SeesAsync(c => c.Path == At("Nueva"));

        kit.Take();
        File.WriteAllText(At("d.mkv.xpart"), "x");
        File.WriteAllText(At("Dentro/y.bin"), "x");   // esa no se pidió
        File.WriteAllText(At("última"), "x");
        await kit.SeesAsync(c => c.Path == At("última"));
        Assert.DoesNotContain(kit.Take(), c => c.Path.EndsWith(".xpart", StringComparison.Ordinal) || c.Path.EndsWith("y.bin", StringComparison.Ordinal));
        File.Move(At("d.mkv.xpart"), At("d.mkv"));   // al acabar de escribirse, aparece
        await kit.SeesAsync(c => c.Path == At("d.mkv"));
    }

    [Fact]
    public async Task A_whole_disk_tells_what_happens_at_any_depth_and_a_thousand_are_a_few_batches()
    {
        using var dir = new TempDir("dir");
        for (var i = 0; i < 1_000; i++)
        {
            dir.File($"a/b/c/{i}.bin", 1);
        }

        using var kit = new Kit();
        using var watching = kit.Observer.Observe(dir.Path, deep: true);
        Assert.True(await watching.Started.WaitAsync(_limit, Ct));
        Directory.Delete(Path.Combine(dir.Path, "a", "b"), recursive: true);
        await kit.SeesAsync(c => c is { Kind: ChangeKind.Gone } && c.Path == Path.Combine(dir.Path, "a", "b") || c.Kind == ChangeKind.Lost);
        Assert.InRange(kit.Batches, 1, 20);
    }

    [Fact]
    public async Task Closing_one_stops_it_and_the_others_go_on()
    {
        using var one = new TempDir("one");
        using var other = new TempDir("other");
        using var kit = new Kit();
        var first = kit.Observer.Observe(one.Path, deep: true);
        using var second = kit.Observer.Observe(other.Path, deep: true);
        Assert.True(await first.Started.WaitAsync(_limit, Ct) && await second.Started.WaitAsync(_limit, Ct));
        first.Dispose();
        Assert.False(first.IsListening);
        one.File("a.bin", 1);
        other.File("b.bin", 1);
        Assert.Equal(other.Path, (await kit.SeesAsync(c => c.Path.EndsWith("b.bin", StringComparison.Ordinal))).Root);
        Assert.DoesNotContain(kit.Take(), c => c.Root == one.Path);
    }

    [Fact]
    public async Task Where_it_cannot_listen_it_says_so()
    {
        using var kit = new Kit();
        using var watching = kit.Observer.Observe(Path.Combine(Path.GetTempPath(), $"no-está-{Guid.NewGuid():N}"), deep: true);
        Assert.False(await watching.Started.WaitAsync(_limit, Ct));
        Assert.False(watching.IsListening);
    }

    // ───────── lo que se junta ─────────

    private static Change One(ChangeKind kind, string path, string? from = null, string root = "r") => new(root, kind, path, from);

    [Fact]
    public void The_same_many_times_is_once_and_the_order_stays()
    {
        var gathered = new Gathered(10);
        foreach (var change in new[]
        {
            One(ChangeKind.Appeared, "a"), One(ChangeKind.Changed, "a"), One(ChangeKind.Changed, "a"),   // crece: aparece una vez
            One(ChangeKind.Changed, "b"), One(ChangeKind.Gone, "b"),
            One(ChangeKind.Renamed, "c", "a"), One(ChangeKind.Appeared, "a"),   // otro «a»: no es el de antes
        })
        {
            gathered.Add(change);
        }

        Assert.Equal([One(ChangeKind.Appeared, "a"), One(ChangeKind.Gone, "b"), One(ChangeKind.Renamed, "c", "a"), One(ChangeKind.Appeared, "a")], gathered.Take());
        Assert.True(gathered.IsEmpty);
    }

    [Fact]
    public void Too_many_is_said_once_and_only_of_that_disk()
    {
        var gathered = new Gathered(5);
        gathered.Add(One(ChangeKind.Gone, "x", root: "otro"));
        for (var i = 0; i < 100; i++)
        {
            gathered.Add(One(ChangeKind.Gone, $"{i}"));
        }

        Assert.Equal([One(ChangeKind.Lost, "r"), One(ChangeKind.Gone, "x", root: "otro")], gathered.Take());
        gathered.Add(One(ChangeKind.Gone, "1"));
        Assert.Equal([One(ChangeKind.Gone, "1")], gathered.Take());
    }

    [Fact]
    public void It_knows_nobody() =>
        Assert.DoesNotContain(typeof(DiskObserver).Assembly.GetReferencedAssemblies(), a => a.Name!.StartsWith("Xpress", StringComparison.Ordinal));
}
