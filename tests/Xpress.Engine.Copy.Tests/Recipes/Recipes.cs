namespace Xpress.Engine.Copy.Tests.Recipes;

// Recetas: los casos típicos de una app, cada uno en un test corto que se compila y se ejecuta en
// cada batería. Son la documentación de «cómo se hace»: si la API cambia, la receta no compila.
// Las enlazan docs/site/empezar.html, AGENTS.md y llms.txt. Solo usan la API pública.

/// <summary>Copiar: una carpeta a varios destinos, con todo por defecto.</summary>
public sealed class CopyRecipe
{
    [Fact]
    public async Task Copy_a_folder_to_two_disks()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        src.File("Photos/beach.jpg", 40_000, seed: 1);

        await using var engine = CopyEngine.Create();
        var job = engine.Copy(Path.Combine(src.Path, "Photos"), to: [a.Path, b.Path]);
        var result = await job.Completion.WaitAsync(Recipe.Timeout, Recipe.Ct);

        Assert.Equal(2, result.Completed);                       // un fichero por destino
        Assertions.SameTree(Path.Combine(src.Path, "Photos"), Path.Combine(a.Path, "Photos"));
    }
}

/// <summary>Seguir una tirada: barra de progreso y frases para el registro o un lector de pantalla.</summary>
public sealed class FollowRecipe
{
    [Fact]
    public async Task Follow_a_job_with_progress_and_sentences()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Docs/report.pdf", 10_000, seed: 1);

        await using var engine = CopyEngine.Create();
        var job = engine.Copy(Path.Combine(src.Path, "Docs"), to: [dst.Path]);

        var lines = new List<string>();
        await foreach (var e in job.ReadEventsAsync(Recipe.Ct))  // desde que se creó; acaba con JobFinished
            lines.Add(engine.Describe(e));

        var progress = job.GetProgress();                       // se pide cuando se quiera: no recorre nada
        Assert.Equal(100, progress.Percent);
        Assert.Contains(lines, l => l.Contains("report.pdf", StringComparison.Ordinal));
    }
}

/// <summary>Mover: el origen se quita solo cuando todos sus destinos lo tienen completo y verificado.</summary>
public sealed class MoveRecipe
{
    [Fact]
    public async Task Move_a_folder()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("Inbox/scan.png", 20_000, seed: 1);

        await using var engine = CopyEngine.Create();
        var job = engine.Copy(Path.Combine(src.Path, "Inbox"), to: [dst.Path], new CopyOptions { Move = new MoveOptions() });
        await job.Completion.WaitAsync(Recipe.Timeout, Recipe.Ct);

        Assert.False(File.Exists(file));
        Assert.True(File.Exists(Path.Combine(dst.Path, "Inbox", "scan.png")));
    }
}

/// <summary>Espejo: el destino queda igual que el origen; lo que sobra en él se borra.</summary>
public sealed class MirrorRecipe
{
    [Fact]
    public async Task Mirror_a_folder()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Music/song.mp3", 30_000, seed: 1);
        var stale = dst.File("Music/old.mp3", 1_000, seed: 2);

        await using var engine = CopyEngine.Create();
        var job = engine.Copy(Path.Combine(src.Path, "Music"), to: [dst.Path], new CopyOptions { Mode = CopyMode.Mirror });
        await job.Completion.WaitAsync(Recipe.Timeout, Recipe.Ct);

        Assert.False(File.Exists(stale));
        Assertions.SameTree(Path.Combine(src.Path, "Music"), Path.Combine(dst.Path, "Music"));
    }
}

/// <summary>Una memoria USB lenta, aislada: su propio lector y escritor, nunca frena a los demás.</summary>
public sealed class IsolateRecipe
{
    [Fact]
    public async Task Isolate_a_slow_usb_stick()
    {
        using var src = new TempDir("src");
        using var disk = new TempDir("disk");
        using var usb = new TempDir("usb");
        src.File("Movie/film.mkv", 2_000_000, seed: 1);

        await using var engine = CopyEngine.Create();
        engine.AddTarget(usb.Path, new TargetConfig { Read = Read.Isolated(chunk: 256.KB()) });
        var job = engine.Copy(Path.Combine(src.Path, "Movie"), to: [disk.Path, usb.Path]);
        var result = await job.Completion.WaitAsync(Recipe.Timeout, Recipe.Ct);

        Assert.Equal(2, result.Completed);
    }
}

/// <summary>Pausar un destino: los demás siguen; al reanudar, termina el suyo.</summary>
public sealed class PauseRecipe
{
    [Fact]
    public async Task Pause_one_target_while_the_others_go_on()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        src.File("Show/E01.mkv", 50_000, seed: 1);

        await using var engine = CopyEngine.Create();
        var slow = engine.AddTarget(b.Path);
        slow.Pause();
        var job = engine.Copy(Path.Combine(src.Path, "Show"), to: [a.Path, b.Path]);

        await Recipe.Until(() => job.GetProgress().FilesCompleted == 1);   // a terminó; b espera
        slow.Resume();
        var result = await job.Completion.WaitAsync(Recipe.Timeout, Recipe.Ct);

        Assert.Equal(2, result.Completed);
    }
}

/// <summary>
/// Retomar: una copia a medias se guarda en el diario y otro motor la continúa. Cada destino se
/// reconoce por su marca de sesión; sin ella (o sin dispositivo) vuelve desconectado y espera.
/// </summary>
public sealed class JournalRecipe
{
    [Fact]
    public async Task Resume_a_copy_from_the_journal()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/E01.mkv", 50_000, seed: 1);
        src.File("Show/E02.mkv", 50_000, seed: 2);

        JournalSession saved;
        await using (var engine = CopyEngine.Create())
        {
            var target = engine.AddTarget(dst.Path);
            await engine.Copy(Path.Combine(src.Path, "Show", "E01.mkv"), to: [dst.Path]).Completion.WaitAsync(Recipe.Timeout, Recipe.Ct);
            target.Pause();                                      // el corte: E02 queda pendiente
            var job = engine.Copy(Path.Combine(src.Path, "Show", "E02.mkv"), to: [dst.Path]);
            await Recipe.Until(() => job.GetProgress() is { IsPlanned: true, Files: 1 });
            saved = engine.GetJournal()!;                        // con EngineOptions.Storage.JournalPath se guarda solo
        }

        await using var again = CopyEngine.Create();
        var resumed = again.Restore(saved)!;
        var result = await resumed.Completion.WaitAsync(Recipe.Timeout, Recipe.Ct);

        Assert.Equal(1, result.Completed);
        Assertions.SameFile(Path.Combine(src.Path, "Show", "E02.mkv"), Path.Combine(dst.Path, "E02.mkv"));
    }
}

internal static class Recipe
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task Until(Func<bool> done)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(Timeout);
        while (!done()) await Task.Delay(10, cts.Token);
    }
}
