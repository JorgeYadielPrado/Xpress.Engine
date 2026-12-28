using static Xpress.Engine.Copy.Tests.Phones.PhoneKit;

namespace Xpress.Engine.Copy.Tests.Phones;

/// <summary>
/// Copiar desde un celular: hace una sola cosa a la vez, se lee una vez para todos los destinos, no se le quita nada y, si se va, lo suyo falla sin
/// esperarlo.
/// </summary>
public sealed class FromPhoneTests
{
    private const string _address = "mtp://C541A071/SID-%7B10001%7D/";
    private const string _other = "mtp://R58N123/SID-%7B10001%7D/";
    private const string _show = _address + "Show";

    /// <summary>Un celular con la carpeta «Show», conectado para copiar de él.</summary>
    private static FakeMtpDriver Phone(CopyEngine engine, int files, int size, string root = _address)
    {
        var phone = new FakeMtpDriver(root: root);
        for (var i = 0; i < files; i++)
        {
            phone.Put($"Show/{(i % 2 == 0 ? "" : "Extras/")}e{i}.bin", Data(size + i * 1000, i));
        }

        engine.Connect(phone);
        return phone;
    }

    private static byte[] Data(int size, int seed)
    {
        var data = new byte[size];
        new Random(seed).NextBytes(data);
        return data;
    }

    /// <summary>En la carpeta está lo del celular, byte a byte, y nada más.</summary>
    private static void Ok(FakeMtpDriver phone, string folder)
    {
        SameTree(Path.Combine(folder, "Show"), phone.Files);
        Assert.Empty(phone.Violations);
    }

    /// <summary>Al llegar a ese byte de un fichero, una sola vez.</summary>
    private static Task Once(FakeMtpDriver phone, long read, Action act)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var once = 0;
        phone.BeforeRead = (_, at) =>
        {
            if (at >= read && Interlocked.Exchange(ref once, 1) == 0)
            {
                act();
                reached.TrySetResult();
            }
        };
        return reached.Task;
    }

    private static bool HasPartials(string folder) => Directory.EnumerateFiles(folder, "*.xpart", SearchOption.AllDirectories).Any();

    [Theory]
    [InlineData(600_000)]
    [InlineData(5_000)]
    [InlineData(1)]
    public async Task It_is_read_once_for_every_target(int size)
    {
        using var one = new TempDir("dst1");
        using var two = new TempDir("dst2");
        using var three = new TempDir("dst3");
        await using var engine = NewEngine();
        var phone = Phone(engine, 6, size);
        var receiver = new FakeMtpDriver(root: _other);
        CopyTarget[] targets =
        [
            await engine.AddTargetAsync(one.Path),
            await engine.AddTargetAsync(two.Path),
            await engine.AddTargetAsync(three.Path, Small with { Read = ReadMode.Isolated }),
            await engine.AddTargetAsync(receiver, Small),
        ];

        var result = await engine.Copy([_show], targets).Ends();

        Assert.Equal((24, 0, 0), (result.Completed, result.Failed, result.Skipped));
        Ok(phone, one.Path);
        Ok(phone, two.Path);
        Ok(phone, three.Path);
        Assert.Equal(phone.Files.Keys.Order(StringComparer.Ordinal), receiver.Files.Keys.Order(StringComparer.Ordinal));
        Assert.All(phone.Files, f => Assert.Equal(f.Value, receiver.Files[f.Key]));
        Assert.Empty(receiver.Violations);
        Assert.Equal(6, phone.Opened.Count);
        Assert.All(phone.Opened, o => Assert.Equal(1, o.Value));
    }

    [Fact]
    public async Task The_date_of_the_phone_is_kept_and_what_is_already_there_is_skipped()
    {
        using var dst = new TempDir("dst");
        await using var engine = NewEngine();
        var phone = Phone(engine, 3, 50_000);
        var target = await engine.AddTargetAsync(dst.Path);
        Assert.Equal(3, (await engine.Copy([_show], [target]).Ends()).Completed);
        Assert.Equal(new DateTime(2024, 3, 9, 12, 0, 0, DateTimeKind.Utc), File.GetLastWriteTimeUtc(Path.Combine(dst.Path, "Show", "e0.bin")));
        Assert.Equal((0, 3), (await engine.Copy([_show], [target]).Ends()) is var again ? (again.Completed, again.Skipped) : default);
        Ok(phone, dst.Path);
    }

    [Fact]
    public async Task One_file_and_the_whole_phone_can_be_copied_without_what_is_hidden()
    {
        using var dst = new TempDir("dst");
        await using var engine = NewEngine();
        var phone = Phone(engine, 2, 5_000);
        phone.Put("Show/.thumbnails/x.jpg", Data(100, 1));
        phone.Put("Show/.nomedia", []);
        phone.Put("suelto.bin", Data(100, 2));
        var target = await engine.AddTargetAsync(dst.Path);
        Assert.Equal(1, (await engine.Copy([_address + "suelto.bin"], [target]).Ends()).Completed);
        Assert.Equal(phone.Files["suelto.bin"], File.ReadAllBytes(Path.Combine(dst.Path, "suelto.bin")));
        Assert.Equal(2, (await engine.Copy([_show], [target]).Ends()).Completed);
        Assert.Equal(["Show/Extras/e1.bin", "Show/e0.bin", "suelto.bin"], Assertions.Files(dst.Path).Select(f => f.Replace('\\', '/')).Order(StringComparer.Ordinal));
        Assert.Empty(phone.Violations);
    }

    // Los dos leen y reciben: cada cable, una cosa a la vez, y ninguno espera al otro para siempre.
    [Fact]
    public async Task Two_phones_can_copy_to_each_other()
    {
        await using var engine = NewEngine();
        var a = Phone(engine, 6, 200_000);
        var b = new FakeMtpDriver(root: _other);
        for (var i = 0; i < 6; i++)
        {
            b.Put($"Fotos/f{i}.jpg", Data(200_000, 100 + i));
        }

        engine.Connect(b);
        var (toA, toB) = (await engine.AddTargetAsync(a, Small), await engine.AddTargetAsync(b, Small));
        var results = await Task.WhenAll(engine.Copy([_show], [toB]).Ends(), engine.Copy([_other + "Fotos"], [toA]).Ends());
        Assert.All(results, r => Assert.Equal((6, 0), (r.Completed, r.Failed)));
        Assert.Equal(12, a.Files.Count);
        Assert.Equal(12, b.Files.Count);
        Assert.All(a.Files, f => Assert.Equal(f.Value, b.Files[f.Key]));
        Assert.Empty(a.Violations);
        Assert.Empty(b.Violations);
    }

    // Mientras se copia a él, lo que hay que copiar de él espera su turno; lo que no es suyo, no.
    [Fact]
    public async Task While_it_is_busy_it_waits_for_its_turn_and_the_rest_goes_on()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var disk = src.File("Disco/x.bin", 50_000, seed: 9);
        await using var engine = NewEngine();
        var phone = Phone(engine, 3, 100_000);
        phone.Busy = true;
        var target = await engine.AddTargetAsync(dst.Path);
        var from = engine.Copy([_show], [target]);
        await UntilAsync(() => phone.BusyAnswers > 1, "se le vuelve a preguntar");
        Assert.Equal(1, (await engine.Copy([disk], [target]).Ends()).Completed);
        Assert.False(from.Completion.IsCompleted);

        phone.Busy = false;
        Assert.Equal((3, 0), (await from.Ends()) is var r ? (r.Completed, r.Failed) : default);
        SameTree(Path.Combine(dst.Path, "Show"), phone.Files);
        Assert.Empty(phone.Violations);
    }

    [Fact]
    public async Task What_waits_for_a_busy_phone_can_be_cancelled()
    {
        using var dst = new TempDir("dst");
        await using var engine = NewEngine();
        var phone = Phone(engine, 3, 1_000);
        phone.Busy = true;
        var job = engine.Copy([_show], [await engine.AddTargetAsync(dst.Path)]);
        await UntilAsync(() => phone.BusyAnswers > 0, "se le preguntó");
        job.Cancel();
        Assert.Equal(0, (await job.Ends()).Completed);
        Assert.Empty(Assertions.Files(dst.Path));
    }

    // Se cancela mientras se le pregunta: cuando contesta «ocupado», ya no hay nada que esperar.
    [Fact]
    public async Task Cancelled_while_it_is_being_asked_it_does_not_wait_for_it()
    {
        using var dst = new TempDir("dst");
        await using var engine = NewEngine();
        var phone = Phone(engine, 3, 1_000);
        var target = await engine.AddTargetAsync(dst.Path);
        var asked = new TaskCompletionSource<CopyJob>(TaskCreationOptions.RunContinuationsAsynchronously);
        phone.BeforeBusy = () => asked.Task.Result.Cancel();
        phone.Busy = true;
        var job = engine.Copy([_show], [target]);
        asked.SetResult(job);
        Assert.Equal((0, 0), (await job.Ends()) is var r ? (r.Completed, r.Failed) : default);
        Assert.Empty(Assertions.Files(dst.Path));
    }

    [Fact]
    public async Task Copying_to_it_and_from_it_at_once_takes_turns()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Nuevo/a.bin", 300_000, seed: 50);
        src.File("Nuevo/b.bin", 300_000, seed: 51);
        await using var engine = NewEngine();
        var phone = Phone(engine, 4, 200_000);
        var (to, disk) = (await engine.AddTargetAsync(phone, Small), await engine.AddTargetAsync(dst.Path));
        var results = await Task.WhenAll(engine.Copy([_show], [disk]).Ends(), engine.Copy([Path.Combine(src.Path, "Nuevo")], [to]).Ends());
        Assert.Equal([(4, 0), (2, 0)], results.Select(r => (r.Completed, r.Failed)));
        Assert.Equal(6, phone.Files.Count);
        Assert.Empty(phone.Violations);
    }

    // No se le espera: quien lo trajo se lo pudo llevar. Lo que estaba a medias no queda como bueno.
    [Fact]
    public async Task Pulling_the_cable_fails_what_is_left_with_its_reason()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var disk = src.File("x.bin", 50_000, seed: 9);
        await using var engine = NewEngine();
        var phone = Phone(engine, 5, 600_000);
        var log = Log(engine);
        var target = await engine.AddTargetAsync(dst.Path);
        _ = Once(phone, 256 * 1024, phone.Unplug);

        var result = await engine.Copy([_show], [target]).Ends();

        Assert.Equal((0, 5), (result.Completed, result.Failed));
        await UntilAsync(() => log.OfType<FileFailed>().Count() == 5, "se dice de cada uno");
        Assert.All(log.OfType<FileFailed>(), f => Assert.Equal(ReasonCode.SourceDisconnected, f.Code));
        Assert.True(await target.IsConnectedAsync());
        Assert.Empty(log.OfType<TargetDisconnected>());
        await UntilAsync(() => !HasPartials(dst.Path), "sin parciales");
        Assert.Empty(Assertions.Files(dst.Path));

        Assert.Equal(1, (await engine.Copy([disk], [target]).Ends()).Completed);   // lo demás sigue
        phone.BeforeRead = null;
        phone.Plug();
        Assert.Equal(5, (await engine.Copy([_show], [target]).Ends()).Completed);
        Assert.Empty(phone.Violations);
    }

    [Fact]
    public async Task One_that_is_not_there_says_so_at_once()
    {
        using var dst = new TempDir("dst");
        await using var engine = NewEngine();
        var phone = Phone(engine, 2, 1_000);
        phone.Unplug();
        var log = Log(engine);
        var target = await engine.AddTargetAsync(dst.Path);
        foreach (var path in new[] { _show, _other + "Fotos" })   // uno que se fue y otro que nunca vino
        {
            await engine.Copy([path], [target]).Ends();
            await UntilAsync(() => log.OfType<ItemFailed>().Any(f => f.Path == path && f.Code == ReasonCode.SourceDisconnected), path);
        }
    }

    [Fact]
    public async Task Something_that_is_no_longer_in_it_is_just_missing()
    {
        using var dst = new TempDir("dst");
        await using var engine = NewEngine();
        Phone(engine, 2, 1_000);
        var log = Log(engine);
        await engine.Copy([_address + "No está"], [await engine.AddTargetAsync(dst.Path)]).Ends();
        await UntilAsync(() => log.OfType<ItemFailed>().Any(f => f.Code == ReasonCode.SourceMissing), "no está");
    }

    [Theory]
    [InlineData("Mala")]    // al preguntarle qué es
    [InlineData("Mala/")]   // al recorrerla
    public async Task A_folder_it_cannot_tell_fails_alone(string broken)
    {
        using var dst = new TempDir("dst");
        await using var engine = NewEngine();
        var phone = Phone(engine, 3, 1_000);
        phone.Put("Mala/x.bin", Data(10, 1));
        phone.Broken = broken;
        var log = Log(engine);
        Assert.Equal(3, (await engine.Copy([_address + "Mala", _show], [await engine.AddTargetAsync(dst.Path)]).Ends()).Completed);
        await UntilAsync(() => log.OfType<ItemFailed>().Any(f => f.Path == _address + "Mala"), "se dice");
    }

    [Fact]
    public async Task Cancelling_leaves_nothing_half_written()
    {
        using var dst = new TempDir("dst");
        await using var engine = NewEngine();
        var phone = Phone(engine, 4, 1_000_000);
        var target = await engine.AddTargetAsync(dst.Path);
        var reached = Once(phone, 256 * 1024, () => { });
        var job = engine.Copy([_show], [target]);
        await reached.WaitAsync(Limit, Ct);
        job.Cancel();
        Assert.True((await job.Ends()).Cancelled > 0);
        await UntilAsync(() => !HasPartials(dst.Path), "sin parciales");
        foreach (var file in Assertions.Files(dst.Path))
        {
            Assert.Equal(phone.Files[file.Replace('\\', '/')], File.ReadAllBytes(Path.Combine(dst.Path, file)));
        }

        Assert.Empty(phone.Violations);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pausing_the_target_and_going_on_finishes_the_same_files(bool now)
    {
        using var dst = new TempDir("dst");
        await using var engine = NewEngine();
        var phone = Phone(engine, 4, 600_000);
        var target = await engine.AddTargetAsync(dst.Path);
        var reached = Once(phone, 128 * 1024, () => target.Pause(now ? PauseAt.Now : PauseAt.NextFile));
        var job = engine.Copy([_show], [target]);
        await reached.WaitAsync(Limit, Ct);
        await UntilAsync(target.IsPausedAsync, "en pausa");
        Assert.False(job.Completion.IsCompleted);
        target.Resume();
        Assert.Equal(4, (await job.Ends()).Completed);
        Ok(phone, dst.Path);
    }

    [Fact]
    public async Task Nothing_is_moved_from_it_nor_copied_to_itself()
    {
        using var dst = new TempDir("dst");
        await using var engine = NewEngine();
        var phone = Phone(engine, 2, 1_000);
        var log = Log(engine);
        var (disk, itself) = (await engine.AddTargetAsync(dst.Path), await engine.AddTargetAsync(phone, Small));
        Assert.ThrowsAny<ArgumentException>(() => { engine.Copy([_show], [disk], new CopyOptions { Move = new MoveOptions() }); });
        var result = await engine.Copy([_show], [disk, itself]).Ends();
        Assert.Equal((2, 2, 0), (result.Completed, result.Skipped, result.Failed));
        await UntilAsync(() => log.OfType<FileSkipped>().Count(s => s.Code == ReasonCode.SameDevice) == 2, "se dice por qué");
        Assert.Equal(2, phone.Files.Count);
        Ok(phone, dst.Path);
    }

    [Fact]
    public async Task No_other_disk_reads_for_it()
    {
        using var dst = new TempDir("dst");
        await using var engine = NewEngine();
        var phone = Phone(engine, 3, 600_000);
        using var go = new ManualResetEventSlim();
        var reached = Once(phone, 128 * 1024, () => go.Wait(Limit));
        var job = engine.Copy([_show], [await engine.AddTargetAsync(dst.Path)]);
        await UntilAsync(async () => (await engine.SnapshotAsync()).Readers.Count == 1, "sale como lector");
        var volume = (await engine.SnapshotAsync()).Readers[0].Volume;
        Assert.Equal(_address.TrimEnd('/'), volume.TrimEnd('/'));
        await Assert.ThrowsAsync<ArgumentException>(() => engine.Reader(volume).SwitchToAsync(dst.Path));
        await Assert.ThrowsAsync<ArgumentException>(() => engine.Reader(volume).AddHelperAsync(dst.Path));
        go.Set();
        await reached.WaitAsync(Limit, Ct);
        Assert.Equal(3, (await job.Ends()).Completed);
        Ok(phone, dst.Path);
    }

    // Un reintento empieza el fichero otra vez: del cable no se lee desde la mitad.
    [Fact]
    public async Task A_failed_read_is_tried_again_from_the_beginning()
    {
        using var dst = new TempDir("dst");
        await using var engine = NewEngine();
        var phone = Phone(engine, 2, 600_000);
        var log = Log(engine);
        _ = Once(phone, 256 * 1024, () => throw new IOException("MTP: fallo de lectura"));
        Assert.Equal((2, 0), (await engine.Copy([_show], [await engine.AddTargetAsync(dst.Path)]).Ends()) is var r ? (r.Completed, r.Failed) : default);
        await UntilAsync(() => log.OfType<FileRetrying>().Any(), "se reintentó");
        Ok(phone, dst.Path);
    }
}
