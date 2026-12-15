using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// Medición, no comprobación: la misma copia con <see cref="BlockMemory.Managed"/> y
/// <see cref="BlockMemory.Native"/>, midiendo el proceso real (working set), las pausas del GC y el
/// tiempo. Solo con <c>XPRESS_BENCH=1</c>; cada caso conviene correrlo en su propio proceso para que
/// el anterior no ensucie la cifra. Con <c>XPRESS_BENCH_OUT</c> añade una línea por caso a ese fichero.
/// </summary>
public sealed class BlockMemoryBenchmarks
{
    private static bool Enabled => Environment.GetEnvironmentVariable("XPRESS_BENCH") == "1";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(BlockMemory.Managed, "big")]
    [InlineData(BlockMemory.Native, "big")]
    [InlineData(BlockMemory.Managed, "small")]
    [InlineData(BlockMemory.Native, "small")]
    public async Task Measure(BlockMemory memory, string load)
    {
        Assert.SkipUnless(Enabled, "Solo con XPRESS_BENCH=1.");

        using var src = new TempDir("bench-src");
        var dirs = Enumerable.Range(0, load == "big" ? 3 : 2).Select(i => new TempDir($"bench-t{i}")).ToList();
        try
        {
            if (load == "big") src.File("Show/big.bin", 2L * 1024 * 1024 * 1024, seed: 1);
            else for (var i = 0; i < 10_000; i++) src.File($"Show/d{i / 500}/s{i}.bin", 2_000 + i * 37 % 200_000, seed: i);
            var show = Path.Combine(src.Path, "Show");

            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            using var process = Process.GetCurrentProcess();
            process.Refresh();
            var baseWs = process.WorkingSet64;
            var pause0 = GC.GetTotalPauseDuration();
            var gen2 = GC.CollectionCount(2);

            await using var engine = CopyEngine.Create(new EngineOptions { Memory = new() { Blocks = memory } });
            // Los pequeños por el lector compartido: si no, van por File.Copy y el pool no entra en juego.
            var targets = dirs.Select(d => engine.AddTarget(d.Path, new TargetConfig { SmallFiles = SmallFileCopy.Shared })).ToList();

            long peakWs = 0, peakNative = 0, peakFootprint = 0;
            using var sampling = new CancellationTokenSource();
            var sampler = Task.Run(async () =>
            {
                while (!sampling.IsCancellationRequested)
                {
                    process.Refresh();
                    peakWs = Math.Max(peakWs, process.WorkingSet64);
                    peakFootprint = Math.Max(peakFootprint, MacVm.Read().Footprint);
                    peakNative = Math.Max(peakNative, engine.Memory.NativeLiveBytes);
                    try { await Task.Delay(25, sampling.Token); } catch (OperationCanceledException) { break; }
                }
            }, Ct);

            var clock = Stopwatch.StartNew();
            var result = await engine.Copy([show], targets).Completion.WaitAsync(TimeSpan.FromMinutes(20), Ct);
            var elapsed = clock.Elapsed;
            process.Refresh();
            var endWs = process.WorkingSet64;

            // El reposo real del engine: a los 2 s sin bloques suelta el pool (y en Managed fuerza el GC).
            await Task.Delay(TimeSpan.FromSeconds(4), Ct);
            process.Refresh();
            var idleWs = process.WorkingSet64;
            var idleNative = engine.Memory.NativeLiveBytes;
            var idleVm = MacVm.Read();
            var gcInfo = GC.GetGCMemoryInfo();
            await sampling.CancelAsync();
            await sampler;

            Assert.Equal(0, result.Failed);
            const double Mb = 1024 * 1024;
            var line = $"{memory,-7} {load,-5} | tiempo {elapsed.TotalSeconds,6:F1} s | WS base {baseWs / Mb,6:F0} MB"
                + $" | pico {peakWs / Mb,6:F0} MB | al acabar {endWs / Mb,6:F0} MB | en reposo {idleWs / Mb,6:F0} MB"
                + $" | nativo pico {peakNative / Mb,5:F0} MB | GC gen2 {GC.CollectionCount(2) - gen2,3}"
                + $" | pausas GC {(GC.GetTotalPauseDuration() - pause0).TotalMilliseconds,7:F0} ms"
                + $" | huella pico {peakFootprint / Mb,6:F0} MB, reposo {idleVm.Footprint / Mb,6:F0} MB (reutilizable {idleVm.Reusable / Mb,5:F0} MB)"
                + $" | reposo: nativo {idleNative / Mb,4:F0} MB, heap {gcInfo.HeapSizeBytes / Mb,5:F0} MB, commit {gcInfo.TotalCommittedBytes / Mb,5:F0} MB";
            TestContext.Current.TestOutputHelper?.WriteLine(line);
            if (Environment.GetEnvironmentVariable("XPRESS_BENCH_OUT") is { Length: > 0 } output)
                await File.AppendAllTextAsync(output, line + Environment.NewLine, Ct);
        }
        finally
        {
            foreach (var dir in dirs) dir.Dispose();
        }
    }

    /// <summary>
    /// La memoria del proceso como la ve macOS (<c>task_info(TASK_VM_INFO)</c>): <c>phys_footprint</c>
    /// es la del Monitor de Actividad; lo «reutilizable» son páginas liberadas que el RSS aún cuenta.
    /// Fuera de macOS, ceros.
    /// </summary>
    private static class MacVm
    {
        private const int TaskVmInfo = 22;

        [DllImport("/usr/lib/libSystem.dylib")]
        private static extern uint mach_task_self();

        [DllImport("/usr/lib/libSystem.dylib")]
        private static extern int task_info(uint task, int flavor, long[] info, ref int count);

        public static (long Footprint, long Reusable) Read()
        {
            if (!OperatingSystem.IsMacOS()) return (0, 0);
            var info = new long[64];
            var count = info.Length * 2;   // en natural_t (4 bytes)
            if (task_info(mach_task_self(), TaskVmInfo, info, ref count) != 0) return (0, 0);
            // task_vm_info_data_t: reusable en el byte 80, phys_footprint en el 144.
            return (info[144 / 8], info[80 / 8]);
        }
    }
}
