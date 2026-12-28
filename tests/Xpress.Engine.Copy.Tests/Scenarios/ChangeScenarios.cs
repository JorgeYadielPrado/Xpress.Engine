namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>
/// Que otro toque el disco mientras se copia: apartar rutas y contadores que dicen lo que hay. El motor no sabe quién lo toca.
/// </summary>
public sealed class ChangeScenarios
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static IEngineUnderTest Create(EngineSetup? setup = null) => Engines.Create(setup ?? new EngineSetup());
    private static CopyTarget Of(TargetRef target) => (CopyTarget)target.Handle;
    private static string In(params string[] parts) => Path.Combine(["Show", .. parts]);

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No se cumplió: {what}");
            await Task.Delay(10, Ct);
        }
    }

    private static string Show(TempDir src, int files = 5, int size = 1_000_000)
    {
        for (var i = 0; i < files; i++)
        {
            src.File($"Show/c{i}.bin", size, seed: i);
        }

        return Path.Combine(src.Path, "Show");
    }

    private static async Task<(int, long)> TotalsAsync(TargetRef target) => await Of(target).InventoryAsync() is var t ? (t.Files, t.Bytes) : default;

    // Se borra lo primero mientras se copia lo demás: ni se cuelga, ni falla nada, y la cuenta es la del disco.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Deleting_what_is_done_while_the_rest_is_copied(bool isolated)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var engine = Create(new EngineSetup { SharedChunk = 64 * 1024, Tap = new IoTap { BeforeWrite = () => Task.Delay(10, Ct) } });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = isolated });
        var job = engine.Copy([Show(src)], [target]);
        await WaitUntilAsync(async () => (await engine.DeliveredAsync(target)).Count >= 1, "uno copiado");

        var first = (await engine.DeliveredAsync(target))[0];
        await using (var change = await Of(target).ChangeAsync([first], cancel: Ct).WaitAsync(_timeout, Ct))
        {
            File.Delete(Path.Combine(dst.Path, first));
            await change.EndAsync().WaitAsync(_timeout, Ct);
        }

        Assert.Equal(new Outcome(5, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        Assert.Equal(4, Assertions.Files(dst.Path).Count);
        Assert.Equal((4, 4_000_000L), await TotalsAsync(target));
        Assert.Equal(4, await engine.WorkCountAsync(target));
        Assert.Contains(engine.Seen, e => e.Kind == "FileDeleted" && e.Path == first);
    }

    // Mientras dura, ese destino acaba el que escribe y no empieza otro; los demás siguen. No es una pausa.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_target_being_touched_starts_nothing_and_the_others_go_on(bool isolated)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var old = Path.GetDirectoryName(src.File("Viejo/v.bin", 10_000))!;
        await using var engine = Create();
        var ta = await engine.AddTargetAsync(a.Path, new TargetSetup { Isolated = isolated });
        var tb = await engine.AddTargetAsync(b.Path, new TargetSetup { Isolated = isolated });
        await engine.Copy([old], [ta]).Completion.WaitAsync(_timeout, Ct);

        var change = await Of(ta).ChangeAsync(["Viejo"], cancel: Ct);
        var show = Show(src);
        var toA = engine.Copy([show], [ta]);
        var toB = engine.Copy([show], [tb]);
        Assert.Equal(new Outcome(5, 0, 0, 0), await toB.Completion.WaitAsync(_timeout, Ct));
        await Task.Delay(300, Ct);
        Assert.False(toA.Completion.IsCompleted);
        Assert.Equal(["Viejo/v.bin"], Assertions.Files(a.Path));
        Assert.False(await engine.IsPausedAsync(ta));

        Directory.Delete(Path.Combine(a.Path, "Viejo"), recursive: true);
        var left = await change.EndAsync();
        Assert.Equal((0, 0L), (left.Files, left.Bytes));
        Assert.Equal(new Outcome(5, 0, 0, 0), await toA.Completion.WaitAsync(_timeout, Ct));
        Assertions.SameTree(show, Path.Combine(a.Path, "Show"));
    }

    // Lo que se copia o espera turno no se toca; cancelado, se espera a que suelte su parcial.
    // El Explorador repasa el destino entero al abrirse: si cae a mitad de una cadena de nombres, lo que está de paso no se fue.
    [Fact]
    public async Task What_is_being_renamed_is_not_taken_for_gone_by_who_looks_meanwhile()
    {
        using var src = new TempDir("src");
        using var usb = new TempDir("usb");
        await using var engine = CopyEngine.Create();
        var target = await engine.AddTargetAsync(usb.Path);
        await engine.Copy([src.File("a.bin", 10)], [target]).Completion.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        var (now, aside) = (Path.Combine(usb.Path, "a.bin"), Path.Combine(usb.Path, "de-paso"));

        await using (var change = await target.ChangeAsync(["a.bin", "de-paso", "b.bin"], cancel: TestContext.Current.CancellationToken))
        {
            File.Move(now, aside);
            Assert.Equal(1, (await target.RefreshAsync()).Files);
            File.Move(aside, Path.Combine(usb.Path, "b.bin"));
            change.Renamed("a.bin", "b.bin");
        }

        Assert.Equal(["b.bin"], await target.DeliveredAsync());
    }

    [Fact]
    public async Task What_is_being_copied_cannot_be_touched_until_it_ends()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var engine = Create(new EngineSetup { SharedChunk = 64 * 1024, Tap = new IoTap { BeforeWrite = () => hold.Task } });
        var target = await engine.AddTargetAsync(dst.Path);
        var job = engine.Copy([Show(src, files: 2, size: 2_000_000)], [target]);
        await WaitUntilAsync(async () => (await engine.WorkAsync(target)).Any(w => w.State == "Copying"), "copiándose");

        foreach (var path in new[] { "Show", In("c0.bin"), In("c1.bin") })
        {
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => Of(target).ChangeAsync([path], cancel: Ct));
            Assert.Contains("c", refused.Message);
        }
        await using (await Of(target).ChangeAsync(["Otra"], cancel: Ct))
        { }              // lo que no es de nadie, sí

        using var tired = new CancellationTokenSource();
        var left = Of(target).ChangeAsync(["Show"], waitForOpen: true, tired.Token);
        var waiting = Of(target).ChangeAsync(["Show"], waitForOpen: true, Ct);
        await tired.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => left);
        Assert.False(waiting.IsCompleted);

        engine.Cancel(target);
        await engine.WorkCountAsync(target);                                  // ya atendió la cancelación
        hold.SetResult();
        await using (await waiting.WaitAsync(_timeout, Ct))
        {
            Assertions.NoPartials(dst.Path);
            if (Directory.Exists(Path.Combine(dst.Path, "Show")))
            {
                Directory.Delete(Path.Combine(dst.Path, "Show"), recursive: true);
            }
        }
        Assert.Equal(2, (await job.Completion.WaitAsync(_timeout, Ct)).Cancelled);
        // El que se cansó de esperar no dejó el destino parado.
        await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal(2, Assertions.Files(dst.Path).Count);
    }

    // Se tira otra vez justo mientras se borra: lo que se vio ahí ya no vale, y no se pierde ningún fichero.
    [Theory]
    [InlineData(false, SyncMode.Copy)]
    [InlineData(true, SyncMode.Copy)]
    [InlineData(false, SyncMode.Mirror)]
    public async Task Dropped_again_while_it_is_deleted_nothing_is_lost(bool looseFile, SyncMode mode)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        await using var engine = Create();
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([show], [target]).Completion.WaitAsync(_timeout, Ct);

        IJobUnderTest again;
        await using (await Of(target).ChangeAsync(["Show"], cancel: Ct))
        {
            // Aún están: sin saber que se van a borrar, se darían por copiados (o por repetidos, si va suelto).
            again = engine.Copy([looseFile ? Path.Combine(show, "c0.bin") : show], [target], new CopySetup { Mode = mode });
            await WaitUntilAsync(async () => again.Completion.IsCompleted || (await engine.WorkAsync(target)).Any(w => w.State == "Queued"), "planificado");
            Directory.Delete(Path.Combine(dst.Path, "Show"), recursive: true);
        }
        var files = looseFile ? 1 : 5;
        Assert.Equal(new Outcome(files, 0, 0, 0), await again.Completion.WaitAsync(_timeout, Ct));
        Assert.Equal(files, Assertions.Files(dst.Path).Count);
        Assert.Equal((files, files * 1_000_000L), await TotalsAsync(target));
        Assert.Equal(files, await engine.WorkCountAsync(target));
    }

    [Fact]
    public async Task Renaming_keeps_counting_and_the_engine_knows_the_new_path()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, files: 3);
        await using var engine = Create();
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([show], [target]).Completion.WaitAsync(_timeout, Ct);

        await using (var change = await Of(target).ChangeAsync(["Show", "Nueva"], cancel: Ct))
        {
            File.Delete(Path.Combine(dst.Path, "Show", "c2.bin"));
            Directory.Move(Path.Combine(dst.Path, "Show"), Path.Combine(dst.Path, "Nueva"));
            change.Renamed("Show", "Nueva");
            Assert.Throws<ArgumentException>(() => change.Renamed("Show", "Otra"));
        }
        string[] now = [Path.Combine("Nueva", "c0.bin"), Path.Combine("Nueva", "c1.bin")];
        Assert.Equal(now, await engine.DeliveredAsync(target));
        Assert.Equal(now, (await engine.WorkAsync(target)).Select(w => w.Path).Order(StringComparer.Ordinal));
        Assert.Equal((2, 2_000_000L), await TotalsAsync(target));

        // Suelto, ya está en su ruta nueva.
        var loose = engine.Copy([Path.Combine(show, "c0.bin")], [target]);
        Assert.Equal(new Outcome(0, 1, 0, 0), await loose.Completion.WaitAsync(_timeout, Ct));
        Assert.Contains(now[0], Assert.Single(await loose.EventsAsync(), e => e.Kind == "FileSkipped").Text);
    }

    // Lo borró otro programa: la cuenta baja al mirarlo; al volver a tirarlo sube, y nunca cuenta dos veces.
    [Fact]
    public async Task What_another_program_deleted_stops_counting_and_comes_back()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src);
        await using var engine = Create();
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([show], [target]).Completion.WaitAsync(_timeout, Ct);
        for (var round = 0; round < 3; round++)
        {
            File.Delete(Path.Combine(dst.Path, "Show", "c1.bin"));
            File.Delete(Path.Combine(dst.Path, "Show", "c3.bin"));
            Assert.Equal(3, (await Of(target).RefreshAsync()).Files);
            Assert.Equal(3, await engine.WorkCountAsync(target));
            Assert.Equal(new Outcome(2, 3, 0, 0), await engine.Copy([show], [target]).Completion.WaitAsync(_timeout, Ct));
            Assert.Equal((5, 5_000_000L), await TotalsAsync(target));
            Assert.Equal(5, await engine.WorkCountAsync(target));
        }
    }

    // Un disco desenchufado no tiene sus ficheros, pero no los borró nadie.
    [Fact]
    public async Task A_target_that_is_not_there_keeps_its_count()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var unplugged = false;
        await using var engine = Create(new EngineSetup { Unplugged = _ => Volatile.Read(ref unplugged) });
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([Show(src)], [target]).Completion.WaitAsync(_timeout, Ct);
        var change = await Of(target).ChangeAsync(["Show"], cancel: Ct);
        Volatile.Write(ref unplugged, true);
        Directory.Move(dst.Path, dst.Path + ".fuera");
        try
        {
            Assert.Equal(5, (await change.EndAsync()).Files);                 // se fue a mitad
            await WaitUntilAsync(async () => !await engine.IsConnectedAsync(target), "desconectado");
            Assert.Equal(5, (await Of(target).RefreshAsync()).Files);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Of(target).ChangeAsync(["Show"], cancel: Ct));
        }
        finally
        {
            Directory.Move(dst.Path + ".fuera", dst.Path);
        }
    }

    [Fact]
    public async Task Deleting_makes_room_for_what_did_not_fit()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var free = 1_500_000L;
        await using var engine = Create(new EngineSetup { FreeSpace = _ => Volatile.Read(ref free), FreeSpaceInterval = TimeSpan.FromMinutes(5) });
        var target = await engine.AddTargetAsync(dst.Path);
        var job = await engine.Copy([Show(src, files: 2)], [target]).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((1, 1), (job.Completed, job.NoRoom));
        await using (await Of(target).ChangeAsync([In("c0.bin")], cancel: Ct))
        {
            File.Delete(Path.Combine(dst.Path, In("c0.bin")));
            Volatile.Write(ref free, 1_500_000L);
        }
        await WaitUntilAsync(async () => (await engine.DeliveredAsync(target)).SequenceEqual([In("c1.bin")]), "entra lo que no cabía");
    }

    [Fact]
    public async Task What_was_deleted_is_not_in_the_saved_session()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var journal = Path.Combine(data.Path, "session.json");
        await using (var engine = Create(new EngineSetup { JournalPath = journal }))
        {
            var target = await engine.AddTargetAsync(dst.Path);
            await engine.Copy([Show(src)], [target]).Completion.WaitAsync(_timeout, Ct);
            await WaitUntilAsync(() => Task.FromResult(engine.ReadJournal(journal)?.Delivered == 5), "guardado entero");
            File.Delete(Path.Combine(dst.Path, In("c0.bin")));
            await Of(target).RefreshAsync();
            await WaitUntilAsync(() => Task.FromResult(engine.ReadJournal(journal)?.Delivered == 4), "guardado");
        }
    }

    [Fact]
    public async Task Paths_outside_and_a_closed_engine()
    {
        using var dst = new TempDir("dst");
        var engine = Create();
        var target = Of(await engine.AddTargetAsync(dst.Path));
        foreach (var path in new[] { "", "..", "../x", Path.GetTempPath() })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => target.ChangeAsync([path], cancel: Ct));
        }

        await Assert.ThrowsAsync<ArgumentException>(() => target.ChangeAsync([], cancel: Ct));
        var open = await target.ChangeAsync(["Show"], cancel: Ct);
        await engine.DisposeAsync().AsTask().WaitAsync(_timeout, Ct);          // con uno abierto se cierra igual
        await open.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => target.ChangeAsync(["Show"], cancel: Ct));
    }

    // La app se olvidó de cerrarlo: el destino no copia, pero el motor se cierra y la tirada termina.
    [Fact]
    public async Task Closing_the_engine_with_a_change_open_and_work_waiting()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var engine = Create();
        var target = await engine.AddTargetAsync(dst.Path);
        var change = await Of(target).ChangeAsync(["Otra"], cancel: Ct);
        var job = engine.Copy([Show(src)], [target]);
        await WaitUntilAsync(async () => await engine.WorkCountAsync(target) == 5, "en cola");
        await engine.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15), Ct);
        Assert.Equal(new Outcome(0, 0, 0, 5), await job.Completion.WaitAsync(_timeout, Ct));
        await change.DisposeAsync();
    }
}
