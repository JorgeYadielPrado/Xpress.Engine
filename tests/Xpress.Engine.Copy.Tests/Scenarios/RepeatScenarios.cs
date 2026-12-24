namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>
/// El mismo fichero (nombre, tamaño y fecha) hacia varias rutas de un destino, y dos distintos hacia la misma: lo que hace cada opción.
/// </summary>
public sealed class RepeatScenarios
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTime _day = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
    private static IEngineUnderTest Create(EngineSetup? setup = null) => Engines.Create(setup ?? new EngineSetup());

    public static TheoryData<bool> Targets => [false, true];

    private static string Write(TempDir dir, string relative, long size = 200_000, int seed = 1, int day = 0)
    {
        var file = dir.File(relative, size, seed);
        File.SetLastWriteTimeUtc(file, _day.AddDays(day));
        return file;
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No se cumplió: {what}");
            await Task.Delay(10, Ct);
        }
    }

    private static async Task<IReadOnlyList<Observed>> SkippedAsync(IJobUnderTest job) => [.. (await job.EventsAsync()).Where(e => e.Kind == "FileSkipped")];

    // Suelto y dentro de su carpeta, en los dos órdenes: queda el primero que se tiró. Esperando o ya copiado.
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public async Task A_loose_file_and_its_folder_leave_one_copy(bool isolated, bool folderFirst, bool alreadyCopied)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var file = Write(src, "Show/video.mkv", 2_000_000);
        Write(src, "Show/otro.mkv", 2_000_000, seed: 2);
        var show = Path.Combine(src.Path, "Show");
        await using var engine = Create();
        var target = await engine.AddTargetAsync(a.Path, new TargetSetup { Isolated = isolated });
        if (!alreadyCopied)
        {
            engine.Pause(target);
        }

        var first = engine.Copy([folderFirst ? show : file], [target]);
        if (alreadyCopied)
        {
            await first.Completion.WaitAsync(_timeout, Ct);
        }

        var second = engine.Copy([folderFirst ? file : show], [target]);
        engine.Resume(target);
        await first.Completion.WaitAsync(_timeout, Ct);

        Assert.Equal(folderFirst ? new Outcome(0, 1, 0, 0) : new Outcome(1, 1, 0, 0), await second.Completion.WaitAsync(_timeout, Ct));
        Assert.Equal(folderFirst ? ["Show/otro.mkv", "Show/video.mkv"] : ["Show/otro.mkv", "video.mkv"], Assertions.Files(a.Path));
        var skipped = Assert.Single(await SkippedAsync(second));
        Assert.Equal("AlreadyOnTarget", skipped.Code);
        Assert.Contains(folderFirst ? Path.Combine("Show", "video.mkv") : "video.mkv", skipped.Text);
        Assert.Equal(2, await engine.WorkCountAsync(target));
    }

    [Theory, MemberData(nameof(Targets))]
    public async Task Copying_every_path_leaves_both(bool isolated)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var file = Write(src, "Show/video.mkv", 2_000_000);
        await using var engine = Create();
        var target = await engine.AddTargetAsync(a.Path, new TargetSetup { Isolated = isolated });
        var job = engine.Copy([file, Path.GetDirectoryName(file)!], [target], new CopySetup { Repeats = Repeated.CopyEveryPath });
        Assert.Equal(new Outcome(2, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        Assert.Equal(["Show/video.mkv", "video.mkv"], Assertions.Files(a.Path));
    }

    // El mismo vídeo en dos discos de origen: lo que manda es dónde cae.
    [Theory]
    [InlineData(Layout.NoStructure, "video.mkv")]
    [InlineData(Layout.KeepFolder, "Show/video.mkv")]
    [InlineData(Layout.OnlyFiles, "video.mkv")]
    public async Task The_same_file_from_two_origins_goes_once(Layout layout, string expected)
    {
        using var d = new TempDir("D");
        using var e = new TempDir("E");
        using var a = new TempDir("a");
        await using var engine = Create();
        var target = await engine.AddTargetAsync(a.Path);
        var job = engine.Copy([Write(d, "Show/video.mkv"), Write(e, "Copia/video.mkv")], [target], new CopySetup { Layout = layout });
        Assert.Equal(new Outcome(1, 1, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        Assert.Equal([expected], Assertions.Files(a.Path));
    }

    // Una carpeta que lleva el mismo fichero en varias rutas llega entera, también si se borra una y se repone.
    [Theory]
    [InlineData(Repeated.SkipAcrossDrops, 3)]
    [InlineData(Repeated.SkipAlways, 1)]
    public async Task Inside_a_folder_the_same_file_goes_to_every_path_by_default(Repeated repeats, int copies)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        foreach (var folder in new[] { "a", "b", "c" })
        {
            Write(src, $"Programa/{folder}/license.txt", 5_000);
        }

        var program = Path.Combine(src.Path, "Programa");
        await using var engine = Create();
        var target = await engine.AddTargetAsync(a.Path);
        var setup = new CopySetup { Repeats = repeats };
        Assert.Equal(new Outcome(copies, 3 - copies, 0, 0), await engine.Copy([program], [target], setup).Completion.WaitAsync(_timeout, Ct));
        Assert.Equal(copies, Assertions.Files(a.Path).Count);
        if (repeats != Repeated.SkipAcrossDrops)
        {
            return;
        }

        File.Delete(Path.Combine(a.Path, "Programa", "b", "license.txt"));
        Assert.Equal(new Outcome(1, 2, 0, 0), await engine.Copy([program], [target], setup).Completion.WaitAsync(_timeout, Ct));
        Assertions.SameTree(program, Path.Combine(a.Path, "Programa"));
    }

    // Se copió, pero alguien lo borró del disco: se copia donde se pide ahora.
    [Fact]
    public async Task What_was_deleted_from_the_disk_does_not_count()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var file = Write(src, "Show/video.mkv");
        await using var engine = Create();
        var target = await engine.AddTargetAsync(a.Path);
        await engine.Copy([file], [target]).Completion.WaitAsync(_timeout, Ct);
        File.Delete(Path.Combine(a.Path, "video.mkv"));
        Assert.Equal(new Outcome(1, 0, 0, 0), await engine.Copy([Path.GetDirectoryName(file)!], [target]).Completion.WaitAsync(_timeout, Ct));
        Assert.Equal(["Show/video.mkv"], Assertions.Files(a.Path));
    }

    // Otro fichero en la misma ruta, con el primero esperando, copiándose o ya copiado: siempre lo mismo.
    [Theory]
    [InlineData(false, Clash.Replace, "esperando")]
    [InlineData(false, Clash.Replace, "copiando")]
    [InlineData(false, Clash.Replace, "copiado")]
    [InlineData(false, Clash.KeepFirst, "esperando")]
    [InlineData(false, Clash.KeepFirst, "copiando")]
    [InlineData(false, Clash.KeepFirst, "copiado")]
    [InlineData(true, Clash.Replace, "esperando")]
    [InlineData(true, Clash.Replace, "copiando")]
    [InlineData(true, Clash.KeepFirst, "copiando")]
    public async Task Another_file_in_the_same_path_does_what_the_option_says(bool isolated, Clash conflicts, string when)
    {
        using var d = new TempDir("D");
        using var e = new TempDir("E");
        using var a = new TempDir("a");
        var one = Write(d, "video.mkv", 12_000_000, seed: 1);
        var two = Write(e, "video.mkv", 9_000_000, seed: 2, day: 3);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        await using var engine = Create(new EngineSetup { SharedChunk = 1024 * 1024, Tap = new IoTap { BeforeWrite = () => when == "copiando" && Interlocked.Increment(ref writes) == 2 ? hold.Task : Task.CompletedTask } });
        var target = await engine.AddTargetAsync(a.Path, new TargetSetup { Isolated = isolated });
        if (when == "esperando")
        {
            engine.Pause(target);
        }

        var first = engine.Copy([one], [target]);
        if (when == "copiado")
        {
            await first.Completion.WaitAsync(_timeout, Ct);
        }

        if (when == "copiando")
        {
            await WaitUntilAsync(() => Task.FromResult(Volatile.Read(ref writes) >= 2), "a mitad");
        }
        else
        {
            await WaitUntilAsync(async () => await engine.WorkCountAsync(target) == 1, "en la lista");
        }

        var second = engine.Copy([two], [target], new CopySetup { Conflicts = conflicts });
        if (conflicts == Clash.KeepFirst)
        {
            await second.Completion.WaitAsync(_timeout, Ct);
        }
        else if (when == "esperando")
        {
            await WaitUntilAsync(async () => (await SkippedAsync(first)).Count == 1, "sustituido");
        }
        else
        {
            await Task.Delay(500, Ct);
        }

        hold.TrySetResult();
        engine.Resume(target);
        var (o1, o2) = (await first.Completion.WaitAsync(_timeout, Ct), await second.Completion.WaitAsync(_timeout, Ct));

        var replaced = conflicts == Clash.Replace;
        Assert.Equal(replaced && when != "copiado" ? new Outcome(0, 1, 0, 0) : new Outcome(1, 0, 0, 0), o1);
        Assert.Equal(replaced ? new Outcome(1, 0, 0, 0) : new Outcome(0, 1, 0, 0), o2);
        Assertions.SameFile(replaced ? two : one, Path.Combine(a.Path, "video.mkv"));
        Assertions.NoPartials(a.Path);
        Assert.Equal(["Done"], (await engine.WorkAsync(target)).Select(w => w.State));
        if (o1.Skipped == 1)
        {
            Assert.Equal("Replaced", Assert.Single(await SkippedAsync(first)).Code);
        }

        if (o2.Skipped == 1)
        {
            Assert.Equal("PathTaken", Assert.Single(await SkippedAsync(second)).Code);
        }
    }

    // Varios seguidos a la misma ruta mientras el primero se copia: queda el último y nadie se pierde.
    [Fact]
    public async Task Several_in_a_row_leave_the_last()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var files = Enumerable.Range(0, 4).Select(i => Write(src, $"v{i}/video.mkv", 6_000_000 + i * 1_000, seed: i, day: i * 2)).ToList();
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        await using var engine = Create(new EngineSetup { SharedChunk = 1024 * 1024, Tap = new IoTap { BeforeWrite = () => Interlocked.Increment(ref writes) == 2 ? hold.Task : Task.CompletedTask } });
        var target = await engine.AddTargetAsync(a.Path);
        var jobs = new List<IJobUnderTest> { engine.Copy([files[0]], [target]) };
        await WaitUntilAsync(() => Task.FromResult(Volatile.Read(ref writes) >= 2), "a mitad");
        jobs.AddRange(files.Skip(1).Select(f => engine.Copy([f], [target])));
        await Task.WhenAll(jobs[1].Completion, jobs[2].Completion).WaitAsync(_timeout, Ct);   // sustituidos sin haber empezado
        await Task.Delay(300, Ct);
        hold.SetResult();

        var outcomes = await Task.WhenAll(jobs.Select(j => j.Completion)).WaitAsync(_timeout, Ct);
        Assert.Equal((1, 3), (outcomes.Sum(o => o.Completed), outcomes.Sum(o => o.Skipped)));
        Assert.Equal(1, outcomes[^1].Completed);
        Assertions.SameFile(files[^1], Path.Combine(a.Path, "video.mkv"));
        Assert.Equal(1, await engine.WorkCountAsync(target));
        Assertions.NoPartials(a.Path);
    }

    // Mover un repetido: su origen se quita, porque ese destino ya lo tiene completo en otra ruta.
    [Theory, MemberData(nameof(Targets))]
    public async Task Moving_a_repeated_file_removes_its_source_only_if_the_target_has_it(bool cancelled)
    {
        using var d = new TempDir("D");
        using var e = new TempDir("E");
        using var a = new TempDir("a");
        var one = Write(d, "Show/video.mkv");
        var two = Write(e, "Copia/video.mkv");
        await using var engine = Create();
        var target = await engine.AddTargetAsync(a.Path);
        engine.Pause(target);
        var first = engine.Copy([one], [target]);
        await WaitUntilAsync(async () => await engine.WorkCountAsync(target) == 1, "en cola");
        var move = engine.Copy([Path.GetDirectoryName(two)!], [target], new CopySetup { Move = true });
        await move.Completion.WaitAsync(_timeout, Ct);
        Assert.True(File.Exists(two));                                        // aún no lo tiene
        if (cancelled)
        {
            engine.Cancel(target);
        }

        engine.Resume(target);
        await first.Completion.WaitAsync(_timeout, Ct);

        if (cancelled)
        {
            await Task.Delay(300, Ct);
            Assert.True(File.Exists(two));
            return;
        }
        await WaitUntilAsync(() => Task.FromResult(!File.Exists(two)), "se quita al llegar el otro");
        Assert.True(File.Exists(one));                                        // ese solo se copiaba
        Assert.Equal(["video.mkv"], Assertions.Files(a.Path));
    }

    // El sustituido no llegó a ningún sitio: su origen se queda.
    [Fact]
    public async Task Moving_a_replaced_file_keeps_its_source()
    {
        using var d = new TempDir("D");
        using var e = new TempDir("E");
        using var a = new TempDir("a");
        var one = Write(d, "video.mkv", seed: 1);
        await using var engine = Create();
        var target = await engine.AddTargetAsync(a.Path);
        engine.Pause(target);
        var move = engine.Copy([one], [target], new CopySetup { Move = true });
        await WaitUntilAsync(async () => await engine.WorkCountAsync(target) == 1, "en cola");
        var other = engine.Copy([Write(e, "video.mkv", seed: 2, day: 4)], [target]);
        await WaitUntilAsync(async () => (await SkippedAsync(move)).Count == 1, "sustituido");
        engine.Resume(target);
        await other.Completion.WaitAsync(_timeout, Ct);
        Assert.Equal(new Outcome(0, 1, 0, 0, Kept: 1), await move.Completion.WaitAsync(_timeout, Ct));
        Assert.True(File.Exists(one));
    }

    // Un repetido no pide sitio: no echa a «No caben» a lo que sí cabe.
    [Fact]
    public async Task A_repeated_file_asks_for_no_room()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var file = Write(src, "Show/1.mkv", 300_000);
        Write(src, "Show/2.mkv", 100_000, seed: 2);
        await using var engine = Create(new EngineSetup { FreeSpace = _ => 450_000 });
        var target = await engine.AddTargetAsync(a.Path);
        engine.Pause(target);
        engine.Copy([file], [target]);
        var folder = engine.Copy([Path.GetDirectoryName(file)!], [target]);
        engine.Resume(target);
        Assert.Equal(new Outcome(1, 1, 0, 0), await folder.Completion.WaitAsync(_timeout, Ct));
    }

    // El que falló sale de la lista cuando el mismo fichero va por otro lado.
    [Fact]
    public async Task A_failed_row_leaves_the_list_when_the_file_goes_somewhere_else()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        var file = Write(src, "Show/video.mkv");
        var full = OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28;
        var writes = 0;
        await using var engine = Create(new EngineSetup { Tap = new IoTap { BeforeWrite = () => Interlocked.Increment(ref writes) == 1 ? throw new IOException("lleno", full) : Task.CompletedTask } });
        var target = await engine.AddTargetAsync(a.Path);
        await engine.Copy([file], [target]).Completion.WaitAsync(_timeout, Ct);
        await engine.Copy([Path.GetDirectoryName(file)!], [target]).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal([Path.Combine("Show", "video.mkv")], (await engine.WorkAsync(target)).Select(w => w.Path));
        await engine.RetryFailedAsync(target);
        await Task.Delay(300, Ct);
        Assert.Equal(["Show/video.mkv"], Assertions.Files(a.Path));
    }

    // El espejo deja la carpeta como el origen aunque el fichero esté también suelto. Y otro destino no cuenta.
    [Fact]
    public async Task A_mirror_and_another_target_do_not_mind()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var file = Write(src, "Show/video.mkv");
        var show = Path.GetDirectoryName(file)!;
        await using var engine = Create();
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);
        await engine.Copy([file], [ta]).Completion.WaitAsync(_timeout, Ct);
        await engine.Copy([show], [ta, tb], new CopySetup { Mode = SyncMode.Mirror }).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal(["Show/video.mkv", "video.mkv"], Assertions.Files(a.Path));
        Assert.Equal(["Show/video.mkv"], Assertions.Files(b.Path));
    }

    // Al seguir una sesión guardada se sabe lo que ya se dejó, y la vista previa dice lo mismo que la copia.
    [Fact]
    public async Task It_survives_a_saved_session_and_the_preview_agrees()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var data = new TempDir("data");
        var file = Write(src, "Show/video.mkv");
        Write(src, "Show/otro.mkv", seed: 2);
        var show = Path.GetDirectoryName(file)!;
        var journal = Path.Combine(data.Path, "session.json");
        await using (var engine = Create(new EngineSetup { JournalPath = journal }))
        {
            await engine.Copy([file], [await engine.AddTargetAsync(a.Path)]).Completion.WaitAsync(_timeout, Ct);
        }

        await using var again = Create();
        await (await again.RestoreAsync(journal)).Completion.WaitAsync(_timeout, Ct);
        var target = await again.AddTargetAsync(a.Path);
        Assert.Equal([Path.Combine("Show", "otro.mkv")], (await again.PreviewAsync([show], target, new CopySetup())).Copy);
        Assert.Equal(new Outcome(1, 1, 0, 0), await again.Copy([show], [target]).Completion.WaitAsync(_timeout, Ct));
        Assert.Equal(["Show/otro.mkv", "video.mkv"], Assertions.Files(a.Path));
    }

    // Mismo nombre y tamaño: con un minuto de diferencia son dos; con lo que redondea una FAT, uno.
    [Theory]
    [InlineData(60, true)]
    [InlineData(2, false)]
    public async Task Files_made_almost_at_once_are_two_unless_the_clock_rounded(int seconds, bool copied)
    {
        using var d = new TempDir("D");
        using var e = new TempDir("E");
        using var a = new TempDir("a");
        var first = Write(d, "Uno/video.mkv", seed: 1);
        var second = Write(e, "Dos/video.mkv", seed: 2);
        File.SetLastWriteTimeUtc(second, _day.AddSeconds(seconds));
        await using var engine = Create();
        var target = await engine.AddTargetAsync(a.Path);
        await engine.Copy([Path.GetDirectoryName(first)!], [target], new CopySetup { Layout = Layout.KeepFolder }).Completion.WaitAsync(_timeout, Ct);

        var result = await engine.Copy([Path.GetDirectoryName(second)!], [target], new CopySetup { Layout = Layout.KeepFolder }).Completion.WaitAsync(_timeout, Ct);

        Assert.Equal(copied ? new Outcome(1, 0, 0, 0) : new Outcome(0, 1, 0, 0), result);
    }
}
