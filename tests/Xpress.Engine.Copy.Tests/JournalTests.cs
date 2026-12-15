using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// Diario de la sesión: si se va la luz o se cierra la app a mitad de copia, lo pendiente se
/// continúa con <see cref="CopyEngine.Restore"/>. Lo terminado no se repite, lo entregado se
/// conserva y el dispositivo se reconoce por su marca.
/// </summary>
public sealed class JournalTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > limit) throw new TimeoutException($"No se cumplió: {what}");
            await Task.Delay(20, Ct);
        }
    }

    private static string MakeShow(TempDir src, int files = 8)
    {
        for (var i = 0; i < files; i++) src.File($"Show/e{i}.bin", 200_000, seed: i);
        return Path.Combine(src.Path, "Show");
    }

    /// <summary>
    /// Copia lenta hasta que se completan <paramref name="completed"/> ficheros; entonces guarda una
    /// copia del diario tal como estaba (lo que quedaría tras un apagón) y cierra el engine.
    /// </summary>
    private static async Task<JournalSession> CutAfterAsync(string show, string dst, string journal, int completed)
    {
        var io = new FakeEngineIo();
        await using var engine = CopyEngine.Create(new EngineOptions { Storage = new() { JournalPath = journal } }, new EngineServices { Io = io });
        engine.Timings.JournalDelay = TimeSpan.Zero;
        io.BeforeWrite = (_, _) => Task.Delay(120);
        await using var log = await EventLog.StartAsync(engine);
        engine.Copy([show], [engine.AddTarget(dst)]);
        await log.WaitForAsync(e => log.Of<FileCompleted>().Count() >= completed, Timeout);
        // El diario se escribe en segundo plano: se espera a que recoja lo completado.
        JournalSession? saved = null;
        await WaitUntilAsync(() => (saved = JournalSession.Read(journal)) is { } s && s.Targets[0].Delivered.Count >= completed,
            "el diario recoge lo completado");
        return saved!;
    }

    [Fact]
    public async Task A_copy_cut_by_a_power_loss_is_continued_from_the_journal()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var show = MakeShow(src);
        var journal = Path.Combine(data.Path, "session.json");

        var saved = await CutAfterAsync(show, dst.Path, journal, completed: 3);
        Assert.True(saved.Files > 0);
        var deliveredBefore = saved.Targets[0].Delivered.Count;
        // Lo que ya tiene su nombre final en el dispositivo (también lo terminado tras escribir el diario).
        var onDisk = Directory.EnumerateFiles(Path.Combine(dst.Path, "Show"), "*.bin").Select(Path.GetFileName).ToHashSet();

        await using var engine = CopyEngine.Create(new EngineOptions { Storage = new() { JournalPath = journal } });
        await using var log = await EventLog.StartAsync(engine);
        var job = engine.Restore(saved);
        Assert.NotNull(job);
        await job.Completion.WaitAsync(Timeout, Ct);

        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
        Assertions.NoPartials(dst.Path);
        // Lo que ya estaba completo no se vuelve a copiar.
        Assert.DoesNotContain(log.Of<FileStarted>(), e => onDisk.Contains(Path.GetFileName(e.Transfer.DestinationPath)));
        var target = Assert.Single(engine.Targets);
        Assert.Equal(saved.Targets[0].SessionId, target.SessionId);
        Assert.Equal(8, target.GetDelivered().Count);
        Assert.True(deliveredBefore >= 3);
        Assert.Equal(8, engine.GetSnapshot().Targets.Single().FilesDone);
        // Terminado: el diario ya no tiene nada sin copiar, solo lo entregado (para reconocer la sesión).
        await WaitUntilAsync(() => JournalSession.Read(journal) is { Unfinished: false } j && j.Targets[0].Delivered.Count == 8, "el diario se queda con lo entregado");
        // La marca se queda: reconoce el dispositivo si vuelve o si otro ocupa su ruta.
        Assert.Equal(engine.Targets.Single().SessionId, SessionMarker.Read(dst.Path));
    }

    [Fact]
    public async Task A_source_changed_after_the_journal_is_copied_again_on_restore()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var show = MakeShow(src);
        var journal = Path.Combine(data.Path, "session.json");

        var saved = await CutAfterAsync(show, dst.Path, journal, completed: 2);
        // Un pendiente que llegó entero justo antes del apagón (versión vieja) y cuyo origen cambió después.
        var pending = saved.Targets[0].Pending[^1];
        var onDevice = Path.Combine(dst.Path, pending.Destination);
        File.Copy(pending.Source, onDevice, overwrite: true);
        File.SetLastWriteTimeUtc(onDevice, pending.LastWriteUtc);
        File.WriteAllBytes(pending.Source, Enumerable.Range(0, (int)pending.Length).Select(i => (byte)(i * 7)).ToArray());
        File.SetLastWriteTimeUtc(pending.Source, pending.LastWriteUtc.AddMinutes(5));

        await using var engine = CopyEngine.Create(new EngineOptions { Storage = new() { JournalPath = journal } });
        var job = engine.Restore(saved);
        Assert.NotNull(job);
        await job.Completion.WaitAsync(Timeout, Ct);

        // Lo del dispositivo era de antes: se copia la versión de ahora.
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
        Assertions.NoPartials(dst.Path);
    }

    [Fact]
    public async Task Closing_the_engine_keeps_the_pending_work_and_the_marker()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var show = MakeShow(src);
        var journal = Path.Combine(data.Path, "session.json");

        await CutAfterAsync(show, dst.Path, journal, completed: 2);

        // Al cerrar se escribe lo pendiente tal cual y la marca se queda en el dispositivo.
        var closed = JournalSession.Read(journal);
        Assert.NotNull(closed);
        Assert.True(closed.Targets[0].Pending.Count > 0);
        Assert.Equal(closed.Targets[0].SessionId, SessionMarker.Read(dst.Path));
    }

    [Fact]
    public async Task A_restored_device_waits_and_is_recognized_by_its_marker_when_it_appears()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var show = MakeShow(src);
        var journal = Path.Combine(data.Path, "session.json");
        var saved = await CutAfterAsync(show, dst.Path, journal, completed: 2);

        // El dispositivo aún no está al continuar.
        var away = dst.Path + "-away";
        Directory.Move(dst.Path, away);
        try
        {
            await using var engine = CopyEngine.Create();
            var job = engine.Restore(saved)!;
            var target = Assert.Single(engine.Targets);
            Assert.False(target.IsConnected);
            await Task.Delay(1500, Ct);
            Assert.False(job.Completion.IsCompleted);

            Directory.Move(away, dst.Path);   // aparece: se reengancha solo por su marca
            await job.Completion.WaitAsync(Timeout, Ct);
            Assert.True(target.IsConnected);
            Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
            Assertions.NoPartials(dst.Path);
        }
        finally
        {
            if (Directory.Exists(away)) Directory.Move(away, dst.Path);
        }
    }

    [Fact]
    public async Task A_device_registered_before_restoring_is_replaced_by_its_session()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var show = MakeShow(src);
        var journal = Path.Combine(data.Path, "session.json");
        var saved = await CutAfterAsync(show, dst.Path, journal, completed: 2);

        await using var engine = CopyEngine.Create();
        engine.AddTarget(dst.Path);   // la app lo activa al arrancar, antes de pulsar «Continuar»
        var job = engine.Restore(saved)!;
        var target = Assert.Single(engine.Targets);
        Assert.True(target.IsConnected);
        Assert.Equal(saved.Targets[0].SessionId, target.SessionId);
        await job.Completion.WaitAsync(Timeout, Ct);
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
        // Y si se vuelve a registrar, es ese mismo.
        Assert.Same(target, engine.AddTarget(dst.Path));
    }

    [Fact]
    public async Task Restoring_into_a_session_that_is_already_there_adds_only_what_is_missing()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var show = MakeShow(src);
        var journal = Path.Combine(data.Path, "session.json");
        var saved = await CutAfterAsync(show, dst.Path, journal, completed: 2);

        await using var engine = CopyEngine.Create();
        var first = engine.Restore(saved)!;
        var second = engine.Restore(saved)!;   // cargar dos veces la misma sesión
        await Task.WhenAll(first.Completion, second.Completion).WaitAsync(Timeout, Ct);
        var target = Assert.Single(engine.Targets);
        Assert.Equal(8, target.GetDelivered().Count);
        Assert.Equal(8, engine.GetSnapshot().Targets.Single().FilesDone);
        Assertions.SameTree(show, Path.Combine(dst.Path, "Show"));
    }

    [Fact]
    public void A_damaged_or_missing_journal_is_ignored()
    {
        using var data = new TempDir("data");
        var path = Path.Combine(data.Path, "session.json");
        Assert.Null(JournalSession.Read(path));
        File.WriteAllText(path, "{\"SavedUtc\":\"2026-01-01T00:00:00Z\",\"Targets\":[{\"SessionId\":");
        Assert.Null(JournalSession.Read(path));
        File.WriteAllText(path, "basura");
        Assert.Null(JournalSession.Read(path));
        File.WriteAllText(path, "{\"SavedUtc\":\"2026-01-01T00:00:00Z\",\"Targets\":[{}]}");
        Assert.Null(JournalSession.Read(path));
    }

    [Fact]
    public async Task A_finished_copy_keeps_only_what_was_delivered_in_the_journal()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var show = MakeShow(src, files: 3);
        var journal = Path.Combine(data.Path, "session.json");

        await using var engine = CopyEngine.Create(new EngineOptions { Storage = new() { JournalPath = journal } });
        engine.Timings.JournalDelay = TimeSpan.Zero;
        await engine.Copy([show], [engine.AddTarget(dst.Path)]).Completion.WaitAsync(Timeout, Ct);
        await engine.DisposeAsync();
        var saved = JournalSession.Read(journal);
        Assert.NotNull(saved);
        Assert.False(saved.Unfinished);
        Assert.Equal(0, saved.Files);
        Assert.Equal(3, Assert.Single(saved.Targets).Delivered.Count);
    }

    [Fact]
    public async Task Reopening_with_the_device_plugged_in_brings_back_its_finished_session()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var show = MakeShow(src, files: 2);
        var journal = Path.Combine(data.Path, "session.json");
        Guid session;
        await using (var first = CopyEngine.Create(new EngineOptions { Storage = new() { JournalPath = journal } }))
        {
            var target = first.AddTarget(dst.Path);
            session = target.SessionId;
            await first.Copy([show], [target]).Completion.WaitAsync(Timeout, Ct);
        }
        var saved = JournalSession.Read(journal)!;

        // Otro arranque: el dispositivo ya está conectado y se registra antes de recuperar nada.
        await using var engine = CopyEngine.Create(new EngineOptions { Storage = new() { JournalPath = Path.Combine(data.Path, "next.json") } });
        var again = engine.AddTarget(dst.Path);
        Assert.Equal(session, again.SessionId);   // su marca vale: sigue con su sesión
        engine.Restore(saved);

        var t = Assert.Single(engine.GetSnapshot().Targets);
        Assert.Equal((2, 2), (t.FilesDone, t.FilesTotal));
        Assert.True(again.IsConnected);
        Assert.Equal(2, again.GetDelivered().Count);
    }

    [Fact]
    public async Task Failed_files_are_kept_in_the_journal_and_come_back_as_errors()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var data = new TempDir("data");
        var show = MakeShow(src, files: 2);
        var journal = Path.Combine(data.Path, "session.json");

        var session = new JournalSession(DateTime.UtcNow, [
            new JournalTarget(Guid.NewGuid(), dst.Path, new Dictionary<string, string>(), JournalConfig.Of(new TargetConfig()), false, [],
                [], [new JournalFile(Path.Combine(show, "e0.bin"), 200_000, File.GetLastWriteTimeUtc(Path.Combine(show, "e0.bin")), Path.Combine("Show", "e0.bin"))]),
        ]);
        session.Write(journal);
        var read = JournalSession.Read(journal)!;

        await using var engine = CopyEngine.Create();
        engine.Restore(read);
        var target = Assert.Single(engine.Targets);
        Assert.Equal(1, engine.GetSnapshot().Targets.Single().FilesFailed);

        // «Copiar ficheros con errores», cuando el dispositivo está.
        Directory.CreateDirectory(Path.Combine(dst.Path, "x"));   // nada especial: solo que existe
        target.Reconnect();
        target.WorkList.RetryFailed();
        await WaitUntilAsync(() => File.Exists(Path.Combine(dst.Path, "Show", "e0.bin")), "se copia el fallido");
        Assertions.SameFile(Path.Combine(show, "e0.bin"), Path.Combine(dst.Path, "Show", "e0.bin"));
    }
}
