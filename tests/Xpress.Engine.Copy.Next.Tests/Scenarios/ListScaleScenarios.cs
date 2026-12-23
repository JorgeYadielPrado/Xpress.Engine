using System.Diagnostics;

namespace Xpress.Engine.Copy.Next.Tests.Scenarios;

/// <summary>
/// Escala: con decenas de miles en cola, planificar, pedir la lista y contarla no se congela. <c>XPRESS_SCALE_FILES</c> cambia cuántos.
/// </summary>
public sealed class ListScaleScenarios
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static bool RunningInCi => string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);

    private static int Files => int.TryParse(Environment.GetEnvironmentVariable("XPRESS_SCALE_FILES"), out var n) ? n : 10_000;

    [Fact]
    public async Task Ten_thousand_small_files_to_three_disks_plan_list_and_copy_fast()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        using var c = new TempDir("c");
        var folder = Path.Combine(src.Path, "Muchos");
        Directory.CreateDirectory(folder);
        for (var i = 0; i < Files; i++) File.WriteAllBytes(Path.Combine(folder, $"f{i:00000}.bin"), [(byte)i, (byte)(i >> 8)]);

        // Nada se lee hasta medir la lista: todo se queda en cola.
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var engine = Engines.Create(new EngineSetup { Tap = new IoTap { BeforeRead = () => hold.Task, BeforeWrite = () => hold.Task } });
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);
        var tc = await engine.AddTargetAsync(c.Path, new TargetSetup { Isolated = true });

        var clock = Stopwatch.StartNew();
        var job = engine.Copy([folder], [ta, tb, tc]);
        var limit = DateTime.UtcNow + TimeSpan.FromMinutes(5);
        while (await engine.WorkCountAsync(ta) < Files || await engine.WorkCountAsync(tb) < Files || await engine.WorkCountAsync(tc) < Files)
        {
            Assert.True(DateTime.UtcNow < limit, "No llegó a tiempo.");
            await Task.Delay(20, Ct);
        }
        var plan = clock.Elapsed;

        var work = await MeasureAsync(async () => (await engine.WorkAsync(ta)).Count);
        var isolated = await MeasureAsync(async () => (await engine.WorkAsync(tc)).Count);
        var count = await MeasureAsync(() => engine.WorkCountAsync(ta));

        var photo = await MeasureAsync(async () => (await engine.ShowAsync(ta)).FilesTotal);

        clock.Restart();
        hold.SetResult();
        await job.Completion.WaitAsync(TimeSpan.FromMinutes(10), Ct);
        var copy = clock.Elapsed;
        TestContext.Current.TestOutputHelper?.WriteLine($"{Files} ficheros × 3: planificar {plan.TotalSeconds:0.00} s, "
            + $"copiar {copy.TotalSeconds:0.00} s, lista {work.TotalMilliseconds:0.0} ms (aislado {isolated.TotalMilliseconds:0.0} ms), "
            + $"contar {count.TotalMilliseconds:0.00} ms, foto {photo.TotalMilliseconds:0.00} ms");
        Assert.True(photo < TimeSpan.FromMilliseconds(50), $"Foto: {photo.TotalMilliseconds:0} ms");

        // Límites holgados para una máquina de CI lenta.
        Assert.True(plan < TimeSpan.FromSeconds(15), $"Planificar: {plan.TotalSeconds:0.0} s");
        if (!RunningInCi) Assert.True(copy < TimeSpan.FromSeconds(120), $"Copiar: {copy.TotalSeconds:0.0} s");
        Assert.True(work < TimeSpan.FromMilliseconds(100), $"Lista: {work.TotalMilliseconds:0} ms");
        Assert.True(isolated < TimeSpan.FromMilliseconds(100), $"Lista aislado: {isolated.TotalMilliseconds:0} ms");
        Assertions.NoPartials(a.Path);
        Assert.Equal(Files, Directory.GetFiles(Path.Combine(a.Path, "Muchos")).Length);
        Assert.Equal(Files, Directory.GetFiles(Path.Combine(c.Path, "Muchos")).Length);
    }

    /// <summary>La mejor de cinco: lo que cuesta de verdad, sin el ruido del JIT ni del GC.</summary>
    private static async Task<TimeSpan> MeasureAsync(Func<Task<int>> action)
    {
        var best = TimeSpan.MaxValue;
        for (var i = 0; i < 5; i++)
        {
            var clock = Stopwatch.StartNew();
            await action();
            if (clock.Elapsed < best) best = clock.Elapsed;
        }
        return best;
    }
}
