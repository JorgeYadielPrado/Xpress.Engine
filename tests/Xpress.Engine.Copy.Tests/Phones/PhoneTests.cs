using static Xpress.Engine.Copy.Tests.Phones.PhoneKit;

namespace Xpress.Engine.Copy.Tests.Phones;

/// <summary>Un celular como destino: no es una carpeta, hace una sola cosa a la vez, no guarda la fecha y se quita sin avisar.</summary>
public sealed class PhoneTests
{
    private const string _address = "mtp://C541A071/SID-%7B10001%7D/";

    private static FakeMtpDriver Phone(long capacity = 1L << 40) => new(capacity, _address);

    // Lo que hay en él, en cuanto deja de tocarlo.
    private static void Ok(string show, FakeMtpDriver phone)
    {
        SameTree(show, phone.Files);
        Assert.Empty(phone.Violations);
    }

    [Fact]
    public async Task It_keeps_the_contract_of_a_driver() => Assert.Empty(await DriverContract.BrokenAsync(() => Phone()));

    [Theory]
    [InlineData(600_000)]
    [InlineData(5_000)]
    public async Task It_gets_every_file_like_the_disk_next_to_it(int size)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 6, size);
        var phone = Phone();
        await using var engine = NewEngine();
        var log = Log(engine);
        var target = await engine.AddTargetAsync(phone, Small);
        var disk = await engine.AddTargetAsync(dst.Path);

        var result = await engine.Copy([show], [target, disk]).Ends();

        Assert.Equal((12, 0, 0), (result.Completed, result.Failed, result.Skipped));
        Ok(show, phone);
        Assertions.SameTree(src.Path, dst.Path);
        Assert.True(phone.HasMarker);
        await UntilAsync(() => log.OfType<FileCompleted>().Any(e => e.Transfer.DestinationPath == _address + "Show/e0.bin"), "se dice con su dirección");
        Assert.Equal(6, (await target.InventoryAsync()).Files);
    }

    // No guarda la fecha: sin saberla, no se puede decir que es el mismo. Lo de esta sesión sí se sabe.
    [Fact]
    public async Task What_the_session_left_there_is_not_sent_twice()
    {
        using var src = new TempDir("src");
        var show = Show(src, 3, 50_000);
        var phone = Phone();
        await using var engine = NewEngine();
        var target = await engine.AddTargetAsync(phone, Small);
        Assert.Equal(3, (await engine.Copy([show], [target]).Ends()).Completed);
        Assert.Equal((0, 3), (await engine.Copy([show], [target]).Ends()) is var again ? (again.Completed, again.Skipped) : default);
        Assert.Equal(3, (await target.RefreshAsync()).Files);
        Ok(show, phone);
    }

    [Fact]
    public async Task Cancelling_leaves_nothing_half_written()
    {
        using var src = new TempDir("src");
        var show = Show(src, 4, 1_000_000);
        var phone = Phone();
        await using var engine = NewEngine();
        var target = await engine.AddTargetAsync(phone, Small);
        var reached = Once(phone, 256 * 1024, 1, () => { });
        var job = engine.Copy([show], [target]);
        await reached.WaitAsync(Limit, Ct);
        job.Cancel();

        Assert.True((await job.Ends()).Cancelled > 0);
        await UntilAsync(() => !HasPartials(phone.Files), "sin parciales");
        foreach (var (path, data) in phone.Files)
        {
            Assert.Equal(File.ReadAllBytes(Path.Combine(src.Path, path)), data);
        }

        Assert.Empty(phone.Violations);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pausing_and_going_on_finishes_the_same_files(bool now)
    {
        using var src = new TempDir("src");
        var show = Show(src, 4, 600_000);
        var phone = Phone();
        await using var engine = NewEngine();
        var target = await engine.AddTargetAsync(phone, Small);
        await Once(phone, 128 * 1024, 1, () => target.Pause(now ? PauseAt.Now : PauseAt.NextFile), engine.Copy([show], [target]), async job =>
        {
            await UntilAsync(target.IsPausedAsync, "en pausa");
            var before = phone.Files.Count;
            await Task.Delay(200, Ct);
            Assert.InRange(phone.Files.Count, before, now ? before : before + 1);
            Assert.False(job.Completion.IsCompleted);
            target.Resume();
            Assert.Equal(4, (await job.Ends()).Completed);
        });
        Assert.Equal(0, phone.Reverts);   // en pausa espera donde iba: no empieza el fichero otra vez
        Ok(show, phone);
    }

    [Fact]
    public async Task Pulling_the_cable_waits_for_it_without_spending_attempts()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 5, 600_000);
        var phone = Phone();
        await using var engine = NewEngine();
        var log = Log(engine);
        var target = await engine.AddTargetAsync(phone, Small);
        var disk = await engine.AddTargetAsync(dst.Path);
        _ = Once(phone, 256 * 1024, 2, phone.Unplug);
        var job = engine.Copy([show], [target, disk]);

        await UntilAsync(async () => !await target.IsConnectedAsync(), "desconectado");
        await UntilAsync(async () => (await disk.InventoryAsync()).Files == 5, "el disco termina sin esperarlo");
        Assert.False(job.Completion.IsCompleted);
        Assert.True(HasPartials(phone.Files));

        phone.Plug();
        Assert.Equal(10, (await job.Ends()).Completed);
        await UntilAsync(() => !HasPartials(phone.Files), "el parcial de antes se quita al volver");
        Assert.Contains(log.OfType<TargetReconnected>(), r => r.TargetId == target.Id && r.How == ReconnectHow.Marker);
        Assert.Empty(log.OfType<FileRetrying>());
        Ok(show, phone);
    }

    // El cliente lo registra otra vez, con otra conexión. Si al volver está ocupado y no deja leer su marca, no entra como otro.
    [Fact]
    public async Task Coming_back_with_another_connection_is_the_same_target()
    {
        using var src = new TempDir("src");
        var show = Show(src, 4, 600_000);
        var phone = Phone();
        await using var engine = NewEngine();
        var target = await engine.AddTargetAsync(phone, Small);
        _ = Once(phone, 128 * 1024, 1, phone.Unplug);
        var job = engine.Copy([show], [target]);
        await UntilAsync(async () => !await target.IsConnectedAsync(), "desconectado");

        phone.MarkerBusy = true;
        phone.Plug();
        var refused = await Assert.ThrowsAsync<ReasonException>(() => engine.AddTargetAsync(phone, Small));
        Assert.Equal(ReasonCode.MarkerUnreadable, refused.Code);
        phone.MarkerBusy = false;
        var again = new OtherConnection(phone);
        Assert.Equal(target, await engine.AddTargetAsync(again, Small));

        Assert.Equal(4, (await job.Ends()).Completed);
        Assert.Single(await engine.TargetsAsync());
        Assert.True(again.Started > 0, "se sigue por la conexión nueva");
        await UntilAsync(() => !HasPartials(phone.Files), "sin parciales");
        Ok(show, phone);
    }

    // Se suelta antes del primer fichero y vuelve por otro puerto, sin marca: sigue en su fila con lo que le faltaba.
    [Fact]
    public async Task One_that_left_with_nothing_copied_comes_back_as_the_same_target()
    {
        using var src = new TempDir("src");
        var show = Show(src, 4, 600_000);
        var phone = Phone();
        await using var engine = NewEngine();
        var target = await engine.AddTargetAsync(phone, Small, At("port-1"));
        _ = Once(phone, 0, 0, phone.Unplug);
        var job = engine.Copy([show], [target]);
        await UntilAsync(async () => !await target.IsConnectedAsync(), "desconectado");
        Assert.DoesNotContain(phone.Files.Keys, k => !k.EndsWith(".xpart", StringComparison.Ordinal));

        phone.LoseMarker();
        phone.Plug();
        Assert.Equal(target, await engine.AddTargetAsync(new OtherConnection(phone), Small, At("port-2")));

        Assert.Equal(4, (await job.Ends()).Completed);
        Assert.Single(await engine.TargetsAsync());
        Assert.True(phone.HasMarker, "su marca se le vuelve a poner");
        await UntilAsync(() => !HasPartials(phone.Files), "sin parciales");
        Ok(show, phone);

        static DeviceData At(string port) => new() { Identity = DeviceIdentity.Of((DeviceIdentity.Unique, "C541A071|SID-10001"), ("pnp", port)) };
    }

    [Fact]
    public async Task A_marker_that_cannot_be_read_does_not_disconnect_it()
    {
        using var src = new TempDir("src");
        var show = Show(src, 2, 50_000);
        var phone = Phone();
        await using var engine = NewEngine();
        var log = Log(engine);
        var target = await engine.AddTargetAsync(phone, Small);
        await engine.Copy([show], [target]).Ends();
        phone.MarkerBusy = true;
        await Task.Delay(500, Ct);   // unas diez miradas
        Assert.True(await target.IsConnectedAsync());
        Assert.Empty(log.OfType<TargetDisconnected>());
    }

    // El sistema aún lo ve, pero ya no atiende: es que se fue, no que el fichero esté mal.
    [Fact]
    public async Task One_that_stops_attending_while_listed_spends_no_attempts()
    {
        using var src = new TempDir("src");
        var show = Show(src, 3, 300_000);
        var phone = Phone();
        phone.GoneOnOpen = 5;
        await using var engine = NewEngine();
        var log = Log(engine);
        var target = await engine.AddTargetAsync(phone, Small);
        Assert.Equal(3, (await engine.Copy([show], [target]).Ends()).Completed);
        Assert.Contains(log.OfType<TargetDisconnected>(), d => d.TargetId == target.Id);
        Assert.Empty(log.OfType<FileRetrying>());
        Ok(show, phone);
    }

    [Fact]
    public async Task One_that_hangs_mid_file_goes_on_when_it_answers()
    {
        using var src = new TempDir("src");
        var show = Show(src, 4, 600_000);
        var phone = Phone();
        await using var engine = NewEngine(stall: TimeSpan.FromMilliseconds(400), probe: TimeSpan.FromMilliseconds(200));
        var log = Log(engine);
        var target = await engine.AddTargetAsync(phone, Small);
        _ = Once(phone, 128 * 1024, 1, phone.Hang);
        var job = engine.Copy([show], [target]);
        await UntilAsync(() => log.OfType<FileRetrying>().Any(r => r.Code == ReasonCode.Stalled), "no contesta: se suelta y se reintenta");
        phone.Unhang();
        Assert.Equal((4, 0), (await job.Ends()) is var r ? (r.Completed, r.Failed) : default);
        await UntilAsync(() => !HasPartials(phone.Files), "sin parciales");
        SameTree(show, phone.Files);
    }

    [Fact]
    public async Task What_it_cannot_do_is_refused_when_adding_it()
    {
        await using var engine = NewEngine();
        await Assert.ThrowsAsync<ArgumentException>(() => engine.AddTargetAsync(Phone(), Small with { Read = ReadMode.Shared }));
        await Assert.ThrowsAsync<ArgumentException>(() => engine.AddTargetAsync(Phone(), Small with { WriteMode = WriteMode.Unbuffered }));
        Assert.Empty(await engine.TargetsAsync());
        var target = await engine.AddTargetAsync(Phone());
        await Assert.ThrowsAsync<ArgumentException>(() => target.SetWriteModeAsync(WriteMode.Unbuffered));
    }

    [Fact]
    public async Task Moving_to_it_and_to_a_disk_removes_the_source()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, 3, 200_000);
        var phone = Phone();
        await using var engine = NewEngine();
        CopyTarget[] targets = [await engine.AddTargetAsync(phone, Small), await engine.AddTargetAsync(dst.Path)];
        var log = Log(engine);
        var result = await engine.Copy([show], targets, new CopyOptions { Move = new MoveOptions() }).Ends();
        Assert.Empty(log.OfType<SourceKept>());
        Assert.Equal((3, 0), (result.SourcesRemoved, result.SourcesKept));
        Assert.Empty(Assertions.Files(src.Path));
        SameTree(Path.Combine(dst.Path, "Show"), phone.Files);
    }

    [Fact]
    public async Task If_it_lost_the_file_the_source_stays()
    {
        using var src = new TempDir("src");
        var show = Show(src, 1, 200_000);
        var phone = Phone();
        phone.Lost = path => path.StartsWith("Show/", StringComparison.Ordinal);
        await using var engine = NewEngine();
        var target = await engine.AddTargetAsync(phone, Small);
        var result = await engine.Copy([show], [target], new CopyOptions { Move = new MoveOptions() }).Ends();
        Assert.Equal((0, 1), (result.SourcesRemoved, result.SourcesKept));
        Assert.Single(Assertions.Files(src.Path));
    }

    // Sesión guardada con el cable quitado: vuelve con su dirección tal cual, y sigue al registrarlo.
    [Fact]
    public async Task A_saved_session_goes_on_when_it_comes_back()
    {
        using var src = new TempDir("src");
        var show = Show(src, 4, 600_000);
        var phone = Phone();
        SavedSession saved;
        await using (var first = NewEngine())
        {
            var target = await first.AddTargetAsync(phone, Small);
            _ = Once(phone, 128 * 1024, 1, phone.Unplug);
            first.Copy([show], [target]);
            await UntilAsync(async () => !await target.IsConnectedAsync(), "desconectado");
            saved = (await first.SessionAsync())!;
        }
        Assert.Equal(_address.TrimEnd('/'), Assert.Single(saved.Targets).Root.TrimEnd('/'));

        await using var engine = NewEngine();
        var job = (await engine.RestoreAsync(saved))[0];
        var restored = Assert.Single(await engine.TargetsAsync());
        Assert.False(await restored.IsConnectedAsync());

        phone.Plug();
        Assert.Equal(restored, await engine.AddTargetAsync(phone, Small));
        var result = await job.Ends();
        Assert.Equal((0, 0), (result.Failed, result.Cancelled));
        await UntilAsync(() => !HasPartials(phone.Files), "sin parciales");
        Ok(show, phone);
    }

    // Lo que no cabe se dice y no se intenta.
    [Fact]
    public async Task What_does_not_fit_waits_in_its_list()
    {
        using var src = new TempDir("src");
        var show = Show(src, 4, 300_000);
        var phone = Phone(capacity: 700_000);
        await using var engine = NewEngine();
        var target = await engine.AddTargetAsync(phone, Small);
        var result = await engine.Copy([show], [target]).Ends();
        Assert.Equal((2, 2, 0), (result.Completed, result.NoRoom, result.Failed));
        Assert.Equal(2, (await target.NoRoom.ItemsAsync()).Count);
    }

    /// <summary>Una vez, con tantos ficheros hechos y tantos bytes del siguiente, hace <paramref name="act"/>.</summary>
    private static Task Once(FakeMtpDriver phone, long written, int files, Action act)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var once = 0;
        phone.BeforeWrite = (_, bytes) =>
        {
            if (bytes < written || phone.Files.Count < files || Interlocked.Exchange(ref once, 1) != 0)
            {
                return;
            }

            act();
            reached.TrySetResult();
        };
        return reached.Task;
    }

    private static async Task Once(FakeMtpDriver phone, long written, int files, Action act, CopyJob job, Func<CopyJob, Task> then)
    {
        await Once(phone, written, files, act).WaitAsync(Limit, Ct);
        await then(job);
    }

    /// <summary>El mismo celular, por otra conexión.</summary>
    private sealed class OtherConnection(ITargetDriver phone) : ITargetDriver
    {
        private int _started;

        public int Started => Volatile.Read(ref _started);
        public string Root => phone.Root;
        public DriverAbilities Can => phone.Can;
        public bool RootExists() => phone.RootExists();
        public bool Responds() => phone.Responds();
        public long? FreeSpace() => phone.FreeSpace();
        public IReadOnlyList<DriverFile?> Stat(IReadOnlyList<string> paths) => phone.Stat(paths);
        public bool DeletePart(string path) => phone.DeletePart(path);
        public bool TryReadMarker(out Guid? session) => phone.TryReadMarker(out session);
        public void WriteMarker(Guid session) => phone.WriteMarker(session);

        public IDriverPart Start(DriverWrite write, Action<string> left)
        {
            Interlocked.Increment(ref _started);
            return phone.Start(write, left);
        }
    }
}
