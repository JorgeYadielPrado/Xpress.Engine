using Xpress.Engine.Copy;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Copiar sin que sea trabajo del destino: ni en su lista, ni en sus cuentas, ni en su historial.</summary>
public sealed class ApartTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);
    private static readonly PasteOptions _apart = new() { Apart = Apart.Now, Existing = Existing.Replace };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string In(params string[] parts) => Path.Combine(parts);

    private static async Task<OperationResult> DoneAsync(Operation operation) => await operation.Completion.WaitAsync(_timeout, Ct);

    /// <summary>El fichero del cliente no puede acabar antes que lo de aparte: hasta entonces, cada trozo suyo va despacio.</summary>
    private sealed class SlowClient : IIoThrottle
    {
        private int _writes;

        public bool IsFree { get; set; }
        public int Writes => Volatile.Read(ref _writes);

        public Task BeforeReadAsync(string path, int size) => Task.CompletedTask;

        public Task BeforeWriteAsync(TargetId target, int size)
        {
            Interlocked.Increment(ref _writes);
            return IsFree ? Task.CompletedTask : Task.Delay(50, Ct);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task It_enters_in_the_middle_of_a_file_without_cutting_it_nor_counting(bool isolated)
    {
        using var src = new TempDir("src");
        using var usb = new TempDir("usb");
        using var history = new TempDir("history");
        var film = src.File("peli.mkv", 64 * 1024 * 1024, seed: 1);
        src.File("Cartel/a.jpg", 3_000_000, seed: 2);
        src.File("Cartel/Dentro/b.txt", 0);
        var slow = new SlowClient();
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64 * 1024, HistoryDir = history.Path }, new EngineServices { Throttle = slow });
        await using var explorer = TestDisk.Explorer(engine);
        var target = await engine.AddTargetAsync(usb.Path, isolated ? new TargetConfig { Isolated = new IsolatedRead(64 * 1024, 256 * 1024) } : new TargetConfig());
        var job = engine.Copy([film], [target]);
        while (slow.Writes < 3)
        {
            await Task.Delay(10, Ct);
        }

        var operation = explorer.Paste([In(src.Path, "Cartel")], usb.Path, _apart);
        Assert.Equal((OperationKind.Apart, usb.Path), (operation.Kind, Assert.Single(operation.Folders)));
        var done = await DoneAsync(operation);
        Assert.Equal((2, 3_000_000L, 0), (done.Files, done.Bytes, done.Failed.Count));
        Assert.False(job.Completion.IsCompleted);
        Assert.Equal(1, await target.WorkCountAsync());
        Assert.Equal(1, (await engine.SnapshotAsync()).Targets.Single().Files.FilesTotal);

        slow.IsFree = true;
        Assert.Equal(1, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
        Assertions.SameFile(film, In(usb.Path, "peli.mkv"));
        Assertions.SameTree(In(src.Path, "Cartel"), In(usb.Path, "Cartel"));
        Assertions.NoPartials(usb.Path);
        Assert.Equal((1, 64L * 1024 * 1024), await target.InventoryAsync() is var has ? (has.Files, has.Bytes) : default);
        await engine.DisposeAsync();
        Assert.DoesNotContain(DayHistory.Read(history.Path, DateOnly.FromDateTime(DateTime.Now)), e => e.Path.Contains("Cartel", StringComparison.Ordinal));
    }

    /// <summary>También lo que se añada mientras espera, y aunque esté en pausa.</summary>
    [Fact]
    public async Task At_the_end_it_waits_until_nothing_is_left()
    {
        using var src = new TempDir("src");
        using var usb = new TempDir("usb");
        var card = src.File("a.jpg", 1_000, seed: 1);
        await using var engine = CopyEngine.Create();
        await using var explorer = TestDisk.Explorer(engine);
        var target = await engine.AddTargetAsync(usb.Path);
        target.Pause();
        var one = engine.Copy([src.File("uno.mkv", 100_000, seed: 2)], [target]);
        while (await target.WorkCountAsync() < 1)
        {
            await Task.Delay(10, Ct);
        }

        var operation = explorer.Paste([card], usb.Path, _apart with { Apart = Apart.AfterWork });
        var two = engine.Copy([src.File("dos.mkv", 100_000, seed: 3)], [target]);
        while (await target.WorkCountAsync() < 2)
        {
            await Task.Delay(10, Ct);
        }

        Assert.Equal(OperationState.Waiting, operation.State);
        Assert.Empty(Assertions.Files(usb.Path));
        target.Resume();
        Assert.Equal(1, (await DoneAsync(operation)).Files);
        Assert.True(one.Completion.IsCompleted && two.Completion.IsCompleted);
        Assert.Equal(3, Assertions.Files(usb.Path).Count);
    }

    /// <summary>Leído entero no es terminado: espera a que esté escrito. Hasta entonces, ni su carpeta.</summary>
    [Fact]
    public async Task At_the_end_it_waits_for_what_is_read_but_not_written()
    {
        using var src = new TempDir("src");
        using var usb = new TempDir("usb");
        var card = src.File("a.jpg", 1_000, seed: 1);
        var slow = new SlowClient();
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64 * 1024 }, new EngineServices { Throttle = slow });
        await using var explorer = TestDisk.Explorer(engine);
        var target = await engine.AddTargetAsync(usb.Path);
        var film = engine.Copy([src.File("peli.mkv", 4 * 1024 * 1024, seed: 2)], [target]);
        while (slow.Writes < 3)
        {
            await Task.Delay(10, Ct);
        }

        var folder = In(usb.Path, "Cartel");
        Directory.CreateDirectory(In(src.Path, "Dentro", "Vacía"));
        var operation = explorer.Paste([card, In(src.Path, "Dentro")], folder, _apart with { Apart = Apart.AfterWork });
        while (slow.Writes < 40)
        {
            Assert.False(Directory.Exists(folder));
            await Task.Delay(10, Ct);
        }

        Assert.Equal((false, OperationState.Waiting), (film.Completion.IsCompleted, operation.State));
        slow.IsFree = true;
        Assert.Equal(1, (await DoneAsync(operation)).Files);
        Assertions.SameFile(card, In(folder, "a.jpg"));
        Assert.True(film.Completion.IsCompleted && Directory.Exists(In(folder, "Dentro", "Vacía")));
    }

    [Fact]
    public async Task What_is_already_the_same_stays_and_what_changed_is_replaced()
    {
        using var src = new TempDir("src");
        using var usb = new TempDir("usb");
        var card = src.File("Cartel/a.jpg", 1_000, seed: 1);
        src.File("Cartel/b.jpg", 1_000, seed: 2);
        await using var engine = TestDisk.Engine(src, usb);
        await using var explorer = TestDisk.Explorer(engine);
        Assert.Equal(2, (await DoneAsync(explorer.Paste([In(src.Path, "Cartel")], usb.Path, _apart))).Files);
        Assert.Empty(await engine.TargetsAsync());   // el disco no pasa a ser un destino

        src.File("Cartel/a.jpg", 2_000, seed: 3);
        var again = await DoneAsync(explorer.Paste([In(src.Path, "Cartel")], usb.Path, _apart));
        Assert.Equal((1, 2_000L, 0), (again.Files, again.Bytes, again.Failed.Count));
        Assertions.SameFile(card, In(usb.Path, "Cartel", "a.jpg"));
    }

    [Fact]
    public async Task What_cannot_be_is_said_and_leaves_nothing_half_done()
    {
        using var src = new TempDir("src");
        using var usb = new TempDir("usb");
        var card = src.File("a.jpg", 1_000, seed: 1);
        await using var engine = TestDisk.Engine(src, usb);
        await using var explorer = TestDisk.Explorer(engine);
        Assert.Throws<ArgumentException>(() => { explorer.Paste([card], usb.Path, _apart with { Move = true }); });

        var missing = await DoneAsync(explorer.Paste([In(src.Path, "no está"), card], usb.Path, _apart));
        Assert.Equal((1, 1), (missing.Files, missing.Failed.Count));
        await Assert.ThrowsAsync<ReasonException>(() => engine.CopyApartAsync(card, In(usb.Path, "otro", "a.jpg"), In(usb.Path, "otro"), _ => { }, Ct));

        using var stop = new CancellationTokenSource();
        src.File("grande.bin", 8_000_000, seed: 4);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.CopyApartAsync(In(src.Path, "grande.bin"), In(usb.Path, "grande.bin"), usb.Path, _ => stop.Cancel(), stop.Token));
        Assert.Equal(["a.jpg"], Assertions.Files(usb.Path));
        Assertions.NoPartials(usb.Path);
    }
}
