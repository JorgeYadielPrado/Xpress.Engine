namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// Borrar desde el explorador lo ya copiado mientras el destino sigue escribiendo lo siguiente: el
/// borrado termina enseguida, la copia sigue sola y nada se queda atascado.
/// </summary>
public sealed class DeleteWhileCopyingTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!condition())
        {
            if (DateTime.UtcNow > limit) throw new TimeoutException($"No se cumplió: {what}");
            await Task.Delay(10, Ct);
        }
    }

    public static TheoryData<bool, bool> Cases => new() { { false, false }, { true, false }, { false, true }, { true, true } };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Deleting_the_first_file_while_the_second_is_written_never_hangs(bool isolated, bool folderOpen)
    {
        for (var round = 0; round < 5; round++)
        {
            using var src = new TempDir("src");
            using var dst = new TempDir("dst");
            for (var i = 0; i < 5; i++) src.File($"Show/c{i}.bin", 1_000_000, seed: i);
            var io = new FakeEngineIo { BeforeWrite = async (_, _) => await Task.Delay(15, Ct) };
            await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() }, new EngineServices { Io = io });
            await using var log = await EventLog.StartAsync(engine);
            var target = engine.AddTarget(dst.Path, isolated ? new TargetConfig { Read = Read.Isolated(64.KB()) } : null);
            using var watch = folderOpen ? target.Explorer.Watch("") : null;
            var job = engine.Copy([Path.Combine(src.Path, "Show")], [target]);

            // Al menos uno: en un equipo lento pueden terminar dos entre una mirada y la siguiente (o
            // entre la espera y leer cuál fue); se borra el primero y lo demás sigue igual.
            await WaitUntilAsync(() => log.Of<FileCompleted>().Any() && engine.GetSnapshot().Targets.Single().FilesDone >= 1,
                "primero copiado, segundo en marcha");
            if (folderOpen) _ = target.Explorer.Browse("Show");

            var first = Path.Combine("Show", Path.GetFileName(log.Of<FileCompleted>().First().Transfer.DestinationPath));
            var delete = Task.Run(() => target.Explorer.Delete([first], keep: "Show", cancellationToken: Ct), Ct);
            var result = await delete.WaitAsync(TimeSpan.FromSeconds(10), Ct);

            Assert.Equal(1, result.Files);
            Assert.Empty(result.Failed);
            Assert.False(File.Exists(Path.Combine(dst.Path, first)));
            var done = await job.Completion.WaitAsync(Timeout, Ct);
            Assert.Equal(0, done.Failed);
            Assert.Equal(4, Directory.GetFiles(Path.Combine(dst.Path, "Show")).Length);
            var stats = engine.GetSnapshot().Targets.Single();
            Assert.Equal((4, 4), (stats.FilesDone, stats.FilesTotal));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nothing_is_written_to_the_target_while_a_delete_runs(bool isolated)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 4; i++) src.File($"Show/c{i}.bin", 1_000_000, seed: i);
        var writes = 0;
        var io = new FakeEngineIo
        {
            BeforeWrite = async (_, _) => { Interlocked.Increment(ref writes); await Task.Delay(10, Ct); },
        };
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() }, new EngineServices { Io = io });
        await using var log = await EventLog.StartAsync(engine);
        var target = engine.AddTarget(dst.Path, isolated ? new TargetConfig { Read = Read.Isolated(64.KB()) } : null);
        var job = engine.Copy([Path.Combine(src.Path, "Show")], [target]);
        // Al menos uno: en un equipo lento pueden terminar dos entre una mirada y la siguiente.
        await WaitUntilAsync(() => log.Of<FileCompleted>().Any(), "primero copiado");

        var during = -1;
        io.OnDelete = _ =>
        {
            // Lo que estaba a mitad ya soltó su trozo: mientras se borra, el destino no escribe.
            Assert.Equal(0, target.Work.WritesInFlight);
            var before = Volatile.Read(ref writes);
            Thread.Sleep(300);
            during = Volatile.Read(ref writes) - before;
        };
        var first = Path.Combine("Show", Path.GetFileName(log.Of<FileCompleted>().First().Transfer.DestinationPath));
        var result = await Task.Run(() => target.Explorer.Delete([first], keep: "Show", cancellationToken: Ct), Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.Equal(1, result.Files);
        Assert.Equal(0, during);
        Assert.False(target.IsPaused);   // borrar no es una pausa del usuario
        Assert.Equal(0, (await job.Completion.WaitAsync(Timeout, Ct)).Failed);
        Assert.Equal(3, Directory.GetFiles(Path.Combine(dst.Path, "Show")).Length);
    }
}

/// <summary>
/// La pausa de un teléfono, según <see cref="TargetConfig.Pause"/>: al momento (por defecto) se queda a
/// mitad del fichero; al terminar el fichero, acaba el que tiene en curso y no empieza otro.
/// </summary>
public sealed class PhonePauseTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(PauseAt.Now)]
    [InlineData(PauseAt.NextFile)]
    public async Task A_paused_phone_stops_where_its_setting_says(PauseAt setting)
    {
        using var src = new TempDir("src");
        for (var i = 0; i < 3; i++) src.File($"Show/e{i}.bin", 600_000, seed: i);
        var phone = new FakeMtpDriver();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        phone.BeforeWrite = (_, written) =>
        {
            if (written > 0 && started.TrySetResult()) release.Task.Wait(Ct);
        };
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(phone, new TargetConfig { Pause = setting, Read = Read.Isolated(64.KB()) });
        var job = engine.Copy([Path.Combine(src.Path, "Show")], [target]);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        target.Pause();   // sin decir cuándo: el de su ajuste
        Assert.True(target.IsPaused);
        release.SetResult();
        await Task.Delay(800, Ct);

        var done = engine.GetSnapshot().Targets.Single().FilesDone;
        if (setting == PauseAt.NextFile)
        {
            // El fichero en curso llegó entero y el siguiente no empezó: el teléfono queda libre.
            Assert.Equal(1, done);
            Assert.Single(phone.Files);
            Assert.DoesNotContain(phone.Files.Keys, k => k.EndsWith(".xpart", StringComparison.Ordinal));
        }
        else Assert.Equal(0, done);   // a mitad: sigue desde ahí al continuar

        target.Resume();
        Assert.Equal(0, (await job.Completion.WaitAsync(TimeSpan.FromSeconds(60), Ct)).Failed);
        Assert.Equal(3, phone.Files.Count);
    }
}

/// <summary>Un borrado lento en un destino no frena las tiradas a los demás; las suyas esperan y van en orden.</summary>
public sealed class DeleteDoesNotStallPlanningTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_slow_delete_on_one_target_never_holds_back_copies_to_another()
    {
        using var src = new TempDir("src");
        using var slow = new TempDir("lento");
        using var other = new TempDir("otro");
        src.File("Viejo/v.bin", 10_000, seed: 1);
        for (var i = 0; i < 3; i++) src.File($"Nuevo/n{i}.bin", 10_000, seed: i + 2);
        var deleting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var io = new FakeEngineIo
        {
            OnDelete = path =>
            {
                if (!path.Contains("v.bin", StringComparison.Ordinal)) return;
                deleting.TrySetResult();
                release.Task.Wait(Ct);
            },
        };
        await using var engine = CopyEngine.Create(new EngineOptions(), new EngineServices { Io = io });
        var a = engine.AddTarget(slow.Path);
        var b = engine.AddTarget(other.Path);
        await engine.Copy([Path.Combine(src.Path, "Viejo")], [a]).Completion.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        var delete = Task.Run(() => a.Explorer.Delete([Path.Combine("Viejo", "v.bin")], cancellationToken: Ct), Ct);
        await deleting.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        // Con el borrado de A a medias: una tirada a A espera; las de B, no.
        var toA = engine.Copy([Path.Combine(src.Path, "Nuevo")], [a]);
        var toB = engine.Copy([Path.Combine(src.Path, "Nuevo")], [b]);
        Assert.Equal(0, (await toB.Completion.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Failed);
        Assert.Equal(3, Directory.GetFiles(Path.Combine(other.Path, "Nuevo")).Length);
        Assert.False(toA.Completion.IsCompleted);

        release.SetResult();
        Assert.Empty((await delete.WaitAsync(TimeSpan.FromSeconds(10), Ct)).Failed);
        Assert.Equal(0, (await toA.Completion.WaitAsync(TimeSpan.FromSeconds(30), Ct)).Failed);
        Assert.Equal(3, Directory.GetFiles(Path.Combine(slow.Path, "Nuevo")).Length);
    }
}
