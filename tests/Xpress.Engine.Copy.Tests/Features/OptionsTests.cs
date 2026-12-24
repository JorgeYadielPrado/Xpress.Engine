using System.Globalization;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>
/// Valores por defecto y validación de las opciones.
/// </summary>
public sealed class OptionsTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Defaults_match_the_design()
    {
        var engine = new EngineOptions();
        Assert.False(engine.CopyEmptyFiles);
        Assert.Null(engine.Culture);

        var copy = new CopyOptions();
        Assert.Equal(Structure.NoStructure, copy.Structure);
        Assert.False(copy.OnlyFiles);
        Assert.True(copy.SkipIdentical);
        Assert.Equal(TimeSpan.FromSeconds(100), copy.IdenticalTolerance);
        Assert.Equal(TimeSpan.FromSeconds(2), copy.RepeatTolerance);

        var target = new TargetConfig();
        Assert.Equal((2 * 1024 * 1024, 200L * 1024 * 1024), (target.Isolated.Chunk, target.Isolated.MaxRam));
        Assert.True(target.CopiesDirect(1024 * 1024));        // 1 MB justo es pequeño
        Assert.False(target.CopiesDirect(1024 * 1024 + 1));
        Assert.False(new TargetConfig { Read = ReadMode.Isolated }.CopiesDirect(1));
    }

    [Fact]
    public void An_impossible_isolated_read_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new IsolatedRead(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new IsolatedRead(chunk: 100, maxRam: 99));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("/abs")]
    [InlineData("../fuera")]
    [InlineData("a/./b")]
    public void A_bad_custom_folder_name_is_rejected(string folder) =>
        Assert.Throws<ArgumentException>(() => Structure.Custom(folder));

    [Fact]
    public void A_custom_folder_can_have_subfolders() =>
        Assert.Equal(Path.Combine("Xpress_Copy", "Cliente"), Structure.Custom("Xpress_Copy\\Cliente").CustomFolder);

    [Fact]
    public async Task Copy_rejects_a_throw_without_paths_or_targets()
    {
        using var dst = new TempDir("dst");
        await using var engine = CopyEngine.Create();
        var target = await engine.AddTargetAsync(dst.Path);

        Assert.Throws<ArgumentException>(() => engine.Copy([], [target]));
        Assert.Throws<ArgumentException>(() => engine.Copy([dst.Path], []));
    }

    // Los ids de dos motores se repiten: con un destino ajeno se copiaría a otro disco.
    [Fact]
    public async Task A_target_of_another_engine_is_refused()
    {
        using var here = new TempDir("here");
        using var there = new TempDir("there");
        await using var engine = CopyEngine.Create();
        await using var other = CopyEngine.Create();
        var mine = await engine.AddTargetAsync(here.Path);
        var foreign = await other.AddTargetAsync(there.Path);

        Assert.Equal(mine.Id, foreign.Id);
        Assert.NotEqual(mine, foreign);
        Assert.Throws<ArgumentException>(() => engine.Copy([there.Path], [foreign]));
        Assert.Equal(mine, engine.Target(mine.Id));
    }

    [Fact]
    public async Task The_same_root_twice_is_the_same_target()
    {
        using var dst = new TempDir("dst");
        await using var engine = CopyEngine.Create();

        var first = await engine.AddTargetAsync(dst.Path);
        var again = await engine.AddTargetAsync(dst.Path + Path.DirectorySeparatorChar);

        Assert.Equal(first, again);
    }

    [Fact]
    public async Task Reasons_come_in_the_language_of_the_engine()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var empty = src.File("vacio.txt", 0);
        await using var engine = CopyEngine.Create(new EngineOptions { Culture = CultureInfo.GetCultureInfo("es") });

        var job = engine.Copy([empty], [await engine.AddTargetAsync(dst.Path)]);
        var events = new List<CopyEvent>();
        await foreach (var e in job.ReadEventsAsync(Ct))
        {
            events.Add(e);
        }

        var skipped = Assert.Single(events.OfType<FileSkipped>());
        Assert.Equal(ReasonCode.EmptyFile, skipped.Code);
        Assert.Equal("Fichero vacío (0 bytes): no se copia.", skipped.Reason);
        Assert.Equal(new JobResult(0, 1, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
    }

    [Fact]
    public async Task Closing_the_engine_ends_every_job()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 40; i++)
        {
            src.File($"Show/{i:00}.bin", 2_000_000, seed: i);
        }

        var engine = CopyEngine.Create();
        var job = engine.Copy([Path.Combine(src.Path, "Show")], [await engine.AddTargetAsync(dst.Path)]);

        await engine.DisposeAsync();

        // Según cuándo llegue el cierre, la tirada pudo no planificar nada: lo que importa es que
        // termina, que no deja parciales y que todo lo que tiene su nombre final está entero.
        var result = await job.Completion.WaitAsync(_timeout, Ct);
        Assert.InRange(result.Completed + result.Cancelled, 0, 40);
        Assert.Equal(0, result.Failed);
        Assertions.NoPartials(dst.Path);
        var landed = Assertions.Files(dst.Path);
        Assert.Equal(result.Completed, landed.Count);
        foreach (var file in landed)
        {
            Assertions.SameFile(Path.Combine(src.Path, file), Path.Combine(dst.Path, file));
        }
    }

    // Cerrado en cualquier momento de la copia: ni un parcial, tampoco el de la marca, y lo que llegó, contado.
    [Fact]
    public async Task Closing_at_any_moment_leaves_nothing_behind_and_counts_what_landed()
    {
        using var src = new TempDir("src");
        for (var i = 0; i < 6; i++)
        {
            src.File($"Show/{i:00}.bin", 300_000, seed: i);
        }

        await Parallel.ForEachAsync(Enumerable.Range(0, 300), new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = Ct }, async (n, cancel) =>
        {
            using var dst = new TempDir("dst");
            var engine = CopyEngine.Create();
            var job = engine.Copy([Path.Combine(src.Path, "Show")], [await engine.AddTargetAsync(dst.Path)]);
            await Task.Delay(n % 12, cancel);
            await engine.DisposeAsync();

            var result = await job.Completion.WaitAsync(_timeout, cancel);
            Assert.Equal(0, result.Failed);
            Assertions.NoPartials(dst.Path);
            Assert.Equal(result.Completed, Assertions.Files(dst.Path).Count);
        });
    }
}
