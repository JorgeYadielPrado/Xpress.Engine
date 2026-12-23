using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices.Tests;

/// <summary>
/// El driver MTP de verdad (<see cref="MtpTargetDriver"/>) contra un teléfono falso a nivel de WPD
/// (<see cref="FakeMtpPhone"/>): se copia como a un disco, byte a byte, sin parciales al terminar,
/// y cancelar, quitar el cable o colgarse nunca dejan un fichero a medias con su nombre final.
/// </summary>
public sealed class MtpTargetDriverTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TargetConfig Config => new() { Read = Read.Isolated(chunk: 64.KB(), maxRam: 256.KB()) };

    private static (MtpDeviceProvider Provider, ITargetDriver Driver) Connect(FakeMtpPhone phone, TimeSpan? watchdog = null, TimeSpan? phoneWait = null, TimeSpan? idleClose = null)
    {
        var provider = new MtpDeviceProvider(phone, phone)
        {
            IdleClose = idleClose ?? TimeSpan.FromSeconds(2),
            Watchdog = watchdog ?? TimeSpan.FromSeconds(60),
            PhoneWait = phoneWait ?? TimeSpan.FromSeconds(30),
            HungPause = TimeSpan.FromMilliseconds(500),
            InfoInterval = TimeSpan.Zero,    // cada repaso vuelve a leerlo (si puede)
            RetryInterval = TimeSpan.Zero,
        };
        provider.Refresh();
        var root = Assert.Single(provider.List()).Root;
        Assert.Equal(FakeMtpPhone.Root, root);
        return (provider, provider.DriverFor(root)!);
    }

    private static string MakeShow(TempDir src, int files, int size)
    {
        var show = Path.Combine(src.Path, "Show");
        Directory.CreateDirectory(Path.Combine(show, "Extras"));
        for (var i = 0; i < files; i++)
        {
            var data = new byte[size + i * 1000];
            new Random(i).NextBytes(data);
            File.WriteAllBytes(Path.Combine(show, i % 2 == 0 ? "" : "Extras", $"e{i}.bin"), data);
        }
        return show;
    }

    /// <summary>Cada fichero del origen está en el teléfono, byte a byte, y no hay nada más (ni parciales).</summary>
    private static void SameTree(string show, FakeMtpPhone phone)
    {
        var expected = Directory.EnumerateFiles(show, "*", SearchOption.AllDirectories)
            .ToDictionary(f => "Show/" + Path.GetRelativePath(show, f).Replace('\\', '/'), File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);
        var files = phone.Files;
        Assert.Equal(expected.Keys.Order(StringComparer.OrdinalIgnoreCase), files.Keys.Order(StringComparer.OrdinalIgnoreCase));
        foreach (var (path, data) in expected) Assert.Equal(data, files[path]);
        Assert.Empty(phone.Violations);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!condition())
        {
            if (DateTime.UtcNow > limit) throw new TimeoutException($"No se cumplió: {what}");
            await Task.Delay(20, Ct);
        }
    }

    [Fact]
    public async Task A_phone_is_a_target_and_gets_every_file_byte_by_byte_with_no_partials_left()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 6, size: 200_000);
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        Assert.False(driver.Capabilities.FileSystem);

        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config);
        Assert.True(target.IsConnected);

        var result = await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(new JobResult(6, 0, 0, 0), result);
        SameTree(show, phone);
        Assert.Equal(6, phone.IdChanges);   // cada renombrado cambió el id: el driver lo volvió a buscar
        Assert.True(phone.HasMarker, "la marca se queda al terminar");
    }

    [Fact]
    public async Task The_phone_connection_stays_open_while_copying_and_closes_once_it_is_unused()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 6, size: 200_000);
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone, idleClose: TimeSpan.FromMilliseconds(300));

        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config);
        Assert.Equal(new JobResult(6, 0, 0, 0), await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct));
        var opened = phone.Opened;

        // Quieto, la app suelta el teléfono: otros programas (el Explorador de Windows) lo pueden usar.
        await WaitUntilAsync(() => phone.OpenNow == 0, "cerrar la conexión");
        // Mirar otra vez lo abre, y vuelve a soltarlo.
        Assert.Contains(((ITargetBrowser)driver).List("Show")!, e => e.Path == "Show/Extras");
        Assert.Equal(opened + 1, phone.Opened);
        await WaitUntilAsync(() => phone.OpenNow == 0, "cerrar la conexión");
        SameTree(show, phone);
    }

    [Fact]
    public async Task A_copy_of_many_files_opens_the_phone_once()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 8, size: 100_000);
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone, idleClose: TimeSpan.FromMilliseconds(300));

        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config);
        await WaitUntilAsync(() => phone.OpenNow == 0, "cerrar la conexión");   // lo que abrió al engancharlo (la marca) ya se cerró
        var before = phone.Opened;
        Assert.Equal(new JobResult(8, 0, 0, 0), await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct));

        Assert.Equal(before + 1, phone.Opened);   // los turnos van seguidos: no se cierra entre ficheros
        SameTree(show, phone);
    }

    [Fact]
    public async Task The_device_list_never_asks_the_phone_while_it_copies_and_it_never_shows_disconnected()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 6, size: 400_000);
        var phone = new FakeMtpPhone();
        var (provider, driver) = Connect(phone);

        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config);
        var job = engine.Copy([show], [target]);
        var everDisconnected = false;
        // La lista se repasa sin parar mientras copia (en la app, cada 2 s; aquí, sin pausa).
        var refresher = Task.Run(async () =>
        {
            while (!job.Completion.IsCompleted)
            {
                provider.Refresh();
                if (!target.IsConnected) everDisconnected = true;
                await Task.Delay(5);
            }
        }, Ct);

        Assert.Equal(new JobResult(6, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        await refresher;
        Assert.False(everDisconnected, "nunca sale desconectado mientras copia");
        Assert.Equal(0, phone.ReadsWhileBusy);   // nunca se le preguntó mientras trabajaba
        Assert.Single(provider.List());
        SameTree(show, phone);
    }

    [Fact]
    public async Task A_phone_busy_for_a_moment_is_asked_again_and_nothing_fails()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 3, size: 100_000);
        var phone = new FakeMtpPhone { BusyRenames = 2 };
        var (_, driver) = Connect(phone);

        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config);
        var result = await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(new JobResult(3, 0, 0, 0), result);
        Assert.Equal(0, phone.BusyRenames);
        SameTree(show, phone);
    }

    [Fact]
    public async Task A_phone_held_by_the_explorer_makes_files_wait_their_turn_without_spending_retries()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 3, size: 100_000);
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone, phoneWait: TimeSpan.FromMilliseconds(100));
        var mtp = Assert.IsType<MtpTargetDriver>(driver);

        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config);
        var retries = 0;
        var waits = 0;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var events = engine.SubscribeEvents(cts.Token);   // suscrito ya, antes de copiar
        var reader = Task.Run(async () =>
        {
            try
            {
                await foreach (var e in events)
                    if (e is FileRetrying) Interlocked.Increment(ref retries);
                    else if (e is FileRequeued { Code: ReasonCode.DeviceBusy }) Interlocked.Increment(ref waits);
            }
            catch (OperationCanceledException) { /* fin */ }
        }, Ct);

        // El explorador tiene el teléfono cogido un buen rato (mucho más que lo que espera la copia).
        var lease = mtp.Phone.Enter(FakeMtpPhone.PnpId, Timeout);
        var job = engine.Copy([show], [target]);
        await WaitUntilAsync(() => Volatile.Read(ref waits) >= 1, "la copia espera su turno");
        await Task.Delay(TimeSpan.FromSeconds(4), Ct);   // sigue esperando: varias vueltas sin turno
        lease.Dispose();

        Assert.Equal(new JobResult(3, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        await cts.CancelAsync();
        await reader;
        Assert.Equal(0, retries);
        Assert.InRange(waits, 1, 3);   // como mucho un aviso por fichero, no uno en cada vuelta
        SameTree(show, phone);
    }

    [Fact]
    public async Task A_phone_that_says_busy_for_a_long_while_makes_files_wait_without_spending_retries()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 3, size: 100_000);
        // Mucho más «ocupado» que lo que aguanta una operación (5 veces): al abrir y al renombrar.
        var phone = new FakeMtpPhone { BusyCreates = 12, BusyRenames = 12 };
        var (_, driver) = Connect(phone);

        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config);
        var retries = 0;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var events = engine.SubscribeEvents(cts.Token);
        var reader = Task.Run(async () =>
        {
            try
            {
                await foreach (var e in events)
                    if (e is FileRetrying or FileFailed) Interlocked.Increment(ref retries);
            }
            catch (OperationCanceledException) { /* fin */ }
        }, Ct);

        Assert.Equal(new JobResult(3, 0, 0, 0), await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct));
        await cts.CancelAsync();
        await reader;
        Assert.Equal(0, retries);
        Assert.Equal(0, phone.BusyCreates);
        Assert.Equal(0, phone.BusyRenames);
        SameTree(show, phone);
    }

    [Fact]
    public void A_phone_that_will_not_delete_a_full_folder_gets_it_emptied_first()
    {
        var phone = new FakeMtpPhone { NoRecursiveDelete = true };
        var (_, driver) = Connect(phone);
        var browser = Assert.IsAssignableFrom<ITargetBrowser>(driver);
        browser.CreateFolder("Show");
        browser.CreateFolder("Show/Extras");
        Assert.NotNull(browser.List("", recursive: true, hidden: false));
        phone.Put("Show/a.bin", [1, 2, 3]);
        phone.Put("Show/Extras/b.bin", [4, 5]);

        browser.Delete("Show");

        Assert.Null(browser.Entry("Show"));
        Assert.Empty(phone.Files);
    }

    [Fact]
    public void A_delete_the_phone_refuses_is_an_error_never_a_silent_success()
    {
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        var browser = Assert.IsAssignableFrom<ITargetBrowser>(driver);
        browser.CreateFolder("Show");
        phone.Put("Show/a.bin", [1, 2, 3]);
        phone.RefusesDeletes = true;

        Assert.Throws<IOException>(() => browser.Delete("Show/a.bin"));
        Assert.Throws<IOException>(() => browser.Delete("Show"));
        Assert.Single(phone.Files);
    }

    [Fact]
    public void Deleting_from_the_explorer_waits_out_a_busy_phone_and_sees_what_changed_outside()
    {
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        var browser = Assert.IsAssignableFrom<ITargetBrowser>(driver);
        browser.CreateFolder("Show");
        Assert.NotNull(browser.List("", recursive: false, hidden: false));   // lo visto: la carpeta está
        phone.BusyDeletes = 8;   // más de lo que aguanta una operación normal
        browser.Delete("Show");
        Assert.Equal(0, phone.BusyDeletes);
        Assert.Null(browser.Entry("Show"));
    }

    // Tras crear una carpeta el teléfono puede estar un rato ocupado: mirar aguanta lo mismo que borrar.
    [Fact]
    public void A_busy_phone_does_not_fail_what_the_user_asks_when_it_looks_first()
    {
        const int Many = 7;   // más de lo que aguanta una operación normal
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        var browser = Assert.IsAssignableFrom<ITargetBrowser>(driver);
        phone.Put("Fotos/a.jpg", [1]);
        browser.CreateFolder("Show");
        phone.BusyReads = Many;
        browser.Delete("Show");
        Assert.Equal(0, phone.BusyReads);
        phone.BusyReads = Many;
        Assert.Single(browser.List("Fotos", recursive: false, hidden: false)!);   // aún no se había mirado
        Assert.Equal(0, phone.BusyReads);
    }

    [Fact]
    public async Task A_file_already_on_the_phone_is_replaced_by_the_new_copy()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 2, size: 100_000);
        var phone = new FakeMtpPhone();
        phone.Put("Show/e0.bin", [1, 2, 3]);
        var (_, driver) = Connect(phone);

        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config);
        var result = await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(new JobResult(2, 0, 0, 0), result);
        SameTree(show, phone);   // uno solo con ese nombre, con lo nuevo
    }

    [Fact]
    public async Task Cancelling_reverts_the_upload_and_leaves_nothing_half_written()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 4, size: 1_500_000);
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancelledNow = new ManualResetEventSlim();
        var once = 0;
        phone.BeforeWrite = (_, written) =>
        {
            // A mitad del segundo fichero se cancela; esa escritura espera a que se haya pedido.
            if (written < 512.KB() || phone.Files.Count < 1 || Interlocked.Exchange(ref once, 1) != 0) return;
            reached.TrySetResult();
            cancelledNow.Wait(Timeout);
        };

        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config);
        var job = engine.Copy([show], [target]);
        await reached.Task.WaitAsync(Timeout, Ct);
        job.Cancel();
        cancelledNow.Set();

        var result = await job.Completion.WaitAsync(Timeout, Ct);
        Assert.True(result.Cancelled > 0);
        Assert.True(phone.Reverts > 0, "cancelar hace Revert");
        Assert.DoesNotContain(phone.Files.Keys, k => k.EndsWith(".xpart", StringComparison.Ordinal));
        foreach (var (path, data) in phone.Files)   // lo que tiene su nombre final está completo
            Assert.Equal(File.ReadAllBytes(Path.Combine(src.Path, path)), data);
        Assert.Empty(phone.Violations);
    }

    [Fact]
    public async Task Pulling_the_cable_mid_file_disconnects_at_once_and_finishes_when_it_comes_back()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 5, size: 600_000);
        var phone = new FakeMtpPhone();
        var (provider, driver) = Connect(phone);
        var pulled = 0;
        phone.BeforeWrite = (_, written) =>
        {
            if (written >= 256.KB() && phone.Files.Count >= 2 && Interlocked.Exchange(ref pulled, 1) == 0) phone.Unplug();
        };

        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config);
        var job = engine.Copy([show], [target]);

        // La lista de teléfonos aún no se ha enterado (no se refresca): el driver lo nota solo.
        await WaitUntilAsync(() => !target.IsConnected, "el teléfono queda desconectado");
        Assert.False(job.Completion.IsCompleted);
        Assert.Equal(0, engine.GetSnapshot().Targets.Single(t => t.Id == target.Id).FilesFailed);
        Assert.Contains(phone.Files.Keys, k => k.EndsWith(".xpart", StringComparison.Ordinal));   // a medias, nunca con el nombre final

        phone.BeforeWrite = null;
        phone.Plug();
        provider.Refresh();

        Assert.Equal(new JobResult(5, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        await WaitUntilAsync(() => !phone.Files.Keys.Any(k => k.EndsWith(".xpart", StringComparison.Ordinal)), "el parcial viejo se borra al volver");
        SameTree(show, phone);
    }

    [Fact]
    public async Task A_phone_that_hangs_is_cancelled_by_the_watchdog_and_the_copy_finishes()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 3, size: 400_000);
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone, watchdog: TimeSpan.FromMilliseconds(400));
        var hung = 0;
        phone.BeforeWrite = (_, written) =>
        {
            if (written >= 128.KB() && phone.Files.Count >= 1 && Interlocked.Exchange(ref hung, 1) == 0) phone.Hang();
        };

        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config);
        var job = engine.Copy([show], [target]);

        Assert.Equal(new JobResult(3, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.Equal(1, hung);
        await WaitUntilAsync(() => !phone.Files.Keys.Any(k => k.EndsWith(".xpart", StringComparison.Ordinal)), "sin parciales");
        SameTree(show, phone);
    }

    [Fact]
    public async Task Without_the_phone_listed_it_is_not_there_like_an_unplugged_disk()
    {
        var phone = new FakeMtpPhone();
        var (provider, driver) = Connect(phone);
        phone.Unplug();
        provider.Refresh();

        Assert.False(driver.RootExists());
        Assert.Null(driver.ReadMarker());
        Assert.False(driver.DeletePart("Show/e0.bin.xpart"));
        Assert.Null(driver.FreeSpace());
        // Como un disco que no está: no se puede añadir (el host solo engancha lo que está).
        await using var engine = CopyEngine.Create();
        Assert.Throws<DirectoryNotFoundException>(() => engine.AddTarget(driver, Config));
    }

    [Fact]
    public void Only_phone_roots_get_a_driver_and_always_the_same_one()
    {
        var phone = new FakeMtpPhone();
        var (provider, driver) = Connect(phone);
        Assert.Same(driver, provider.DriverFor(FakeMtpPhone.Root));
        Assert.Null(provider.DriverFor("/Volumes/USB"));
        Assert.Null(provider.DriverFor(@"E:\"));
        Assert.Null(new MtpDeviceProvider(phone).DriverFor(FakeMtpPhone.Root));   // sin conector, solo lista
    }

    // ───────── el explorador del teléfono ─────────

    [Fact]
    public async Task Browsing_while_uploading_shows_what_was_seen_or_says_it_is_busy_and_never_cuts_the_file()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 3, size: 300_000);
        var phone = new FakeMtpPhone();
        phone.Put("Fotos/a.jpg", new byte[10]);
        var (_, driver) = Connect(phone);
        var browser = (ITargetBrowser)driver;

        var live = browser.Browse("Fotos");
        Assert.False(live.FromCache);
        Assert.Equal(["Fotos/a.jpg"], live.Entries!.Select(e => e.Path));
        Assert.Contains(browser.Browse("").Entries!, e => e is { Path: "Fotos", IsFolder: true });

        // Desde dentro de una subida (el teléfono está cogido): lo visto, o «ocupado».
        TargetListing? cached = null;
        Exception? busy = null;
        phone.BeforeWrite = (_, written) =>
        {
            if (written == 0 || cached is not null) return;
            cached = browser.Browse("Fotos");
            try { browser.Browse("Nunca"); }
            catch (Exception e) { busy = e; }
        };
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config);
        Assert.Equal(new JobResult(3, 0, 0, 0), await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct));

        Assert.NotNull(cached);
        Assert.True(cached.FromCache);
        Assert.NotNull(cached.AsOf);
        Assert.Equal(["Fotos/a.jpg"], cached.Entries!.Select(e => e.Path));
        Assert.NotNull(busy);
        Assert.Equal(ReasonCode.TargetBusy, EngineErrors.ReasonOf(busy));
        Assert.EndsWith(".bin", (string)EngineErrors.ArgsOf(busy)[1]!);
        phone.BeforeWrite = null;

        // Libre: se lee en vivo, con lo copiado y sin la marca.
        var after = browser.Browse("Show");
        Assert.False(after.FromCache);
        Assert.Contains(after.Entries!, e => e is { Path: "Show/Extras", IsFolder: true });
        Assert.DoesNotContain(browser.Browse("").Entries!, e => e.Path == ".xpress-session");
        // Por el engine: el mismo explorador que un disco, con lo entregado marcado.
        Assert.Contains(target.Explorer.Browse("Show").Entries, e => e is { Name: "e0.bin", State: EntryState.Delivered });
        var deleted = target.Explorer.Delete(["Show/Extras"], cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(1, deleted.Files);
        Assert.Null(browser.Entry("Show/Extras"));
        Assert.Equal(2, engine.GetSnapshot().Targets.Single().FilesDone);   // los contadores dicen lo que hay
        var files = phone.Files;
        Assert.Equal(3, files.Count);   // los 2 que quedan y la foto que ya estaba
        foreach (var f in Directory.EnumerateFiles(show))
            Assert.Equal(File.ReadAllBytes(f), files["Show/" + Path.GetRelativePath(show, f).Replace('\\', '/')]);
        Assert.Empty(phone.Violations);
    }

    [Fact]
    public async Task Renaming_and_deleting_folders_from_the_explorer_never_leaves_stale_ids_for_the_copy()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 4, size: 100_000);
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        var browser = (ITargetBrowser)driver;
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config);
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);

        // Renombrar la carpeta (el teléfono le da otro id) y volver a copiar: se crea «Show» de nuevo.
        browser.Move("Show", "Serie");
        Assert.Null(browser.Entry("Show"));
        Assert.True(browser.Entry("Serie")!.IsFolder);
        Assert.Throws<NotSupportedException>(() => browser.Move("Serie/e0.bin", "Otra/e0.bin"));
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(8, phone.Files.Count);
        Assert.Equal(phone.Files["Show/e0.bin"], phone.Files["Serie/e0.bin"]);

        // Borrar una carpeta se lleva lo de dentro, y la copia vuelve a crearla.
        browser.Delete("Serie");
        Assert.Null(browser.Entry("Serie"));
        Assert.All(phone.Files.Keys, k => Assert.StartsWith("Show/", k));
        browser.Delete("Show/Extras");
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        SameTree(show, phone);

        // Crear carpeta, el listado recursivo y el espacio.
        browser.CreateFolder("Show/Nueva");
        Assert.Throws<IOException>(() => browser.CreateFolder("Show/Nueva"));
        Assert.True(browser.Entry("Show/Nueva")!.IsFolder);
        var all = browser.List("Show", recursive: true)!;
        Assert.Contains(all, e => e.Path == "Show/Extras/e1.bin");
        Assert.Contains(all, e => e.Path == "Show/Nueva");
        Assert.Equal((1L << 39, 1L << 40), browser.Space());
    }
    [Fact]
    public async Task Deleting_from_the_explorer_takes_the_files_off_the_work_list_like_a_disk()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 4, size: 100_000);
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config);
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(4, target.WorkList.Count);

        // Un fichero y una carpeta: dejan la lista y los contadores, como en un disco.
        var result = target.Explorer.Delete([Path.Combine("Show", "e0.bin"), Path.Combine("Show", "Extras")], cancellationToken: Ct);
        Assert.Empty(result.Failed);
        Assert.Equal(3, result.Files);
        Assert.Equal(1, target.WorkList.Count);
        Assert.Equal(1, engine.GetSnapshot().Targets.Single().FilesDone);

        // Borrado en el propio teléfono: al leer la carpeta en vivo deja de contar, como en un disco vigilado.
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(4, target.WorkList.Count);
        var browser = (ITargetBrowser)driver;
        browser.Delete("Show/e2.bin");
        browser.Delete("Show/Extras/e1.bin");
        target.Explorer.Browse("Show");
        Assert.Equal(3, target.WorkList.Count);
        target.Explorer.Browse(Path.Combine("Show", "Extras"));
        Assert.Equal(2, target.WorkList.Count);
        Assert.Equal(2, engine.GetSnapshot().Targets.Single().FilesDone);
    }

    /// <summary>
    /// El celular se indexa como un disco (por su driver): se ve el pulso del indexado y el tamaño de
    /// sus carpetas. Lo que borra la app no cuenta como «borrado fuera».
    /// </summary>
    [Fact]
    public async Task A_phone_is_indexed_through_its_driver_like_a_disk()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 4, size: 100_000);
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config with { IndexDepth = IndexDepth.Full });
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(4, target.WorkList.Count);

        // Raíz, Show y Show/Extras, leídos por el driver.
        await WaitUntilAsync(() => target.Explorer.Index is { Complete: true, Folders: >= 3 }, "el celular indexado entero");
        Assert.Equal(4, target.WorkList.Count);   // indexar no da nada por borrado
        var show0 = target.Explorer.Browse("").Entries.Single(e => e.Name == "Show");
        Assert.Equal(3, show0.Items);        // e0, e2 y Extras: del índice
        Assert.NotNull(show0.Size);          // el tamaño de la carpeta sale del índice

        // Borrar desde la app: deja de contar una vez, y no como «borrado fuera».
        var result = target.Explorer.Delete([Path.Combine("Show", "e0.bin")], cancellationToken: Ct);
        Assert.Empty(result.Failed);
        Assert.Equal(3, target.WorkList.Count);
        await WaitUntilAsync(() => target.Explorer.Index is { Complete: true }, "el índice al día");
        target.Explorer.Browse("Show");
        Assert.Equal(3, target.WorkList.Count);
        Assert.Equal(3, engine.GetSnapshot().Targets.Single().FilesDone);
    }

    /// <summary>
    /// Indexar nunca es la prioridad: con el índice recorriendo un celular lento, mirar una carpeta y
    /// borrar no esperan a que acabe; el índice les cede el teléfono y sigue después.
    /// </summary>
    [Fact]
    public async Task Indexing_a_phone_never_holds_back_deleting_or_browsing()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 4, size: 50_000);
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        var browser = (ITargetBrowser)driver;
        browser.CreateFolder("Lote");
        for (var i = 0; i < 30; i++) browser.CreateFolder($"Lote/f{i:D2}");
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config with { IndexDepth = IndexDepth.Full });
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(4, target.WorkList.Count);

        // Cada carpeta tarda en listarse, como en un teléfono real: el índice tiene trabajo para rato.
        phone.ListDelay = TimeSpan.FromMilliseconds(80);
        await WaitUntilAsync(() => target.Explorer.Index is { Folders: >= 3, Complete: false }, "el índice recorriendo el celular");

        // Mirar una carpeta: como mucho espera a la carpeta que el índice tiene entre manos.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.NotNull(browser.List("Show"));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"mirar esperó {watch.Elapsed} al índice");

        // Borrar: tampoco espera al índice, y deja los contadores bien.
        watch.Restart();
        var result = target.Explorer.Delete(["Show"], cancellationToken: Ct);
        Assert.Empty(result.Failed);
        Assert.Equal(4, result.Files);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"borrar esperó {watch.Elapsed} al índice");
        Assert.Equal(0, target.WorkList.Count);
        Assert.DoesNotContain(phone.Files.Keys, k => k.StartsWith("Show", StringComparison.OrdinalIgnoreCase));

        // Después, el índice sigue y termina.
        await WaitUntilAsync(() => target.Explorer.Index is { Complete: true }, "el índice termina después");
        Assert.Equal(0, target.WorkList.Count);
        Assert.Empty(phone.Violations);
    }

    /// <summary>
    /// «Indexar todo» en un celular llega al final aunque el teléfono dé errores que no son de E/S
    /// (WPD/COM): antes uno de esos mataba el lector de fondo y el indexado se quedaba cortado.
    /// </summary>
    [Fact]
    public async Task Full_indexing_of_a_phone_survives_errors_and_reaches_the_end()
    {
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        // Ya en el teléfono (no creadas por el driver, que las sabría sin leerlas): el índice las lee.
        for (var i = 0; i < 6; i++) phone.Put($"A{i}/B/C/f.txt", [1]);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(driver, Config with { IndexDepth = IndexDepth.Full });
        phone.ComListFailures = 4;

        // Raíz + 6 × (A, B, C): todas, pese a los errores.
        await WaitUntilAsync(() => target.Explorer.Index is { Complete: true, Folders: >= 19 }, "el celular indexado entero");
        Assert.Equal(0, phone.ComListFailures);
    }

    /// <summary>
    /// Un celular se explora como algo virtual: indexado al conectarlo, después navegar sale de la memoria
    /// y no se relee nada de fondo. Lo que hace la app (borrar) se apunta sin preguntar al teléfono.
    /// </summary>
    [Fact]
    public async Task Browsing_an_indexed_phone_comes_from_memory_and_never_asks_the_phone()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 4, size: 50_000);
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config with { IndexDepth = IndexDepth.Full, VirtualExplorer = true });
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        await WaitUntilAsync(() => target.Explorer.Index is { Complete: true, Folders: >= 3 }, "el celular indexado");

        var before = phone.FolderLists;
        for (var i = 0; i < 5; i++)
        {
            Assert.Contains(target.Explorer.Browse("").Entries, e => e.Name == "Show");
            Assert.Equal(3, target.Explorer.Browse("Show").Entries.Count);
            Assert.NotEmpty(target.Explorer.Browse(Path.Combine("Show", "Extras")).Entries);
        }
        // Ni la navegación ni el índice vuelven a preguntar al teléfono (unos segundos de margen).
        await Task.Delay(TimeSpan.FromSeconds(4), Ct);
        Assert.Equal(before, phone.FolderLists);

        // Borrar desde la app: la memoria lo apunta y la carpeta se sigue viendo sin preguntar.
        Assert.Empty(target.Explorer.Delete([Path.Combine("Show", "e0.bin")], cancellationToken: Ct).Failed);
        var after = phone.FolderLists;
        Assert.DoesNotContain(target.Explorer.Browse("Show").Entries, e => e.Name == "e0.bin");
        Assert.Equal(after, phone.FolderLists);
        Assert.Equal(3, target.WorkList.Count);
    }

    /// <summary>
    /// Con el explorador virtual, mirar (navegar, vigilar, buscar, comprobar un nombre) sale de la memoria
    /// aunque el teléfono esté a mitad de un fichero: no se le pregunta ni se le espera. Lo que sí cambia
    /// el teléfono (crear) espera solo a ese fichero, no a toda la copia.
    /// </summary>
    [Fact]
    public async Task With_the_virtual_explorer_looking_never_waits_for_a_busy_phone_and_a_new_folder_goes_before_the_next_file()
    {
        using var src = new TempDir();
        var show = MakeShow(src, files: 4, size: 50_000);
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64.KB() });
        var target = engine.AddTarget(driver, Config with { IndexDepth = IndexDepth.Full, VirtualExplorer = true });
        await engine.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        await WaitUntilAsync(() => target.Explorer.Index is { Complete: true, Folders: >= 3 }, "el celular indexado");

        // Otra copia se queda a mitad de su primer fichero, con el teléfono cogido.
        var more = Path.Combine(src.Path, "Mas");
        Directory.CreateDirectory(more);
        for (var i = 0; i < 3; i++) File.WriteAllBytes(Path.Combine(more, $"m{i}.bin"), new byte[200_000]);
        using var release = new ManualResetEventSlim();
        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var foldersAtNextFile = -1;
        phone.BeforeWrite = (name, _) =>
        {
            if (name.StartsWith("m0", StringComparison.Ordinal) && holding.TrySetResult()) release.Wait(Timeout);
            if (name.StartsWith("m1", StringComparison.Ordinal)) Interlocked.CompareExchange(ref foldersAtNextFile, phone.FoldersMade, -1);
        };
        var job = engine.Copy([more], [target]);
        await holding.Task.WaitAsync(Timeout, Ct);

        var lists = phone.FolderLists;
        await Task.Run(() =>
        {
            using (target.Explorer.Watch("")) using (target.Explorer.Watch("Show")) { }
            Assert.Contains(target.Explorer.Browse("").Entries, e => e.Name == "Show");
            Assert.Equal(3, target.Explorer.Browse("Show").Entries.Count);
            Assert.Contains(target.Explorer.Search("e1", cancellationToken: Ct).Entries, e => e.Name == "e1.bin");
            Assert.Throws<IOException>(() => target.Explorer.CreateFolder("Show", "Extras"));   // cogido: lo sabe la memoria
        }, Ct).WaitAsync(TimeSpan.FromSeconds(3), Ct);
        Assert.Equal(lists, phone.FolderLists);

        // Crear sí necesita el teléfono: espera al fichero en curso y pasa antes que el siguiente.
        var made = phone.FoldersMade;
        var created = Task.Run(() => target.Explorer.CreateFolder("Show", "Nueva"), Ct);
        await Task.Delay(300, Ct);
        Assert.False(created.IsCompleted);
        release.Set();
        Assert.Equal(Path.Combine("Show", "Nueva"), await created.WaitAsync(Timeout, Ct));
        Assert.Equal(new JobResult(3, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.Equal(made + 1, foldersAtNextFile);
        Assert.Contains(target.Explorer.Browse("Show").Entries, e => e.Name == "Nueva");
    }

    /// <summary>Las carpetas excluidas (Android) no se indexan; entrar en ellas sí las lee, y solo esa.</summary>
    [Fact]
    public async Task Skipped_phone_folders_are_not_indexed_but_open_when_visited()
    {
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        var browser = (ITargetBrowser)driver;
        browser.CreateFolder("DCIM");
        browser.CreateFolder("DCIM/Camera");
        browser.CreateFolder("Android");
        for (var i = 0; i < 10; i++) browser.CreateFolder($"Android/data{i}");
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(driver, Config with { IndexDepth = IndexDepth.Full, IndexSkip = ["Android"], VirtualExplorer = true });

        // Raíz, DCIM y DCIM/Camera: Android y lo de dentro quedan fuera.
        await WaitUntilAsync(() => target.Explorer.Index is { Complete: true }, "el celular indexado");
        Assert.Equal(3, target.Explorer.Index!.Folders);

        // Entrar en Android lo lee (solo esa carpeta), y no arranca el recorrido de lo de dentro.
        Assert.Equal(10, target.Explorer.Browse("Android").Entries.Count);
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        Assert.Equal(4, target.Explorer.Index!.Folders);

        // Cambiarlas en caliente rehace el índice con las nuevas.
        target.Explorer.SetIndexSkip(["DCIM"]);
        await WaitUntilAsync(() => target.Explorer.Index is { Complete: true, Folders: 12 }, "el índice sin DCIM y con Android");
    }

    /// <summary>Un borrado que el teléfono no hace a la primera se vuelve a probar antes de darlo por fallido.</summary>
    [Fact]
    public void A_delete_the_phone_ignores_once_is_retried_and_one_it_always_refuses_still_fails()
    {
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        var browser = (ITargetBrowser)driver;
        phone.Put("Fotos/a.jpg", [1, 2, 3]);
        phone.Put("Fotos/b.jpg", [4, 5, 6]);

        phone.IgnoredDeletes = 2;   // dos veces «hecho» sin borrar: al tercero, borrado
        browser.Delete("Fotos/a.jpg");
        Assert.Null(browser.Entry("Fotos/a.jpg"));

        phone.RefusesDeletes = true;   // siempre que no: falla, con su razón
        var refused = Assert.Throws<IOException>(() => browser.Delete("Fotos/b.jpg"));
        Assert.NotNull(EngineErrors.ReasonOf(refused));
        Assert.NotNull(browser.Entry("Fotos/b.jpg"));
    }

    [Fact]
    public void Creating_a_folder_the_phone_refuses_or_does_not_keep_is_a_clear_error_never_a_silent_success()
    {
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        var browser = (ITargetBrowser)driver;

        phone.ComCreateFailures = 1;
        var refused = Assert.Throws<IOException>(() => browser.CreateFolder("Nueva"));
        Assert.Equal(ReasonCode.PhoneCreateFailed, EngineErrors.ReasonOf(refused));
        Assert.Null(browser.Entry("Nueva"));

        phone.FoldersVanish = true;
        var gone = Assert.Throws<IOException>(() => browser.CreateFolder("Nueva"));
        Assert.Equal(ReasonCode.PhoneFolderNotCreated, EngineErrors.ReasonOf(gone));

        phone.FoldersVanish = false;
        browser.CreateFolder("Nueva");
        Assert.True(browser.Entry("Nueva")!.IsFolder);
    }

    [Fact]
    public void Creating_a_folder_asks_the_phone_for_it_alone_and_never_reads_its_parent_again()
    {
        var phone = new FakeMtpPhone();
        var (_, driver) = Connect(phone);
        var browser = (ITargetBrowser)driver;
        phone.Put("Fotos/a.jpg", [1]);
        Assert.Single(browser.Browse("Fotos").Entries!);

        var before = phone.FolderLists;
        browser.CreateFolder("Fotos/Nueva");
        browser.CreateFolder("Fotos/Nueva/Dentro");   // la recién creada se sabe vacía: tampoco se lee

        Assert.Equal(before, phone.FolderLists);
        Assert.Contains(browser.Browse("Fotos").Entries!, e => e is { Path: "Fotos/Nueva", IsFolder: true });
        Assert.True(browser.Entry("Fotos/Nueva/Dentro")!.IsFolder);
        Assert.True(browser.ChecksNames);
        var taken = Assert.Throws<IOException>(() => browser.CreateFolder("Fotos/Nueva"));
        Assert.Equal(ReasonCode.PhoneNameTaken, EngineErrors.ReasonOf(taken));
    }
}
