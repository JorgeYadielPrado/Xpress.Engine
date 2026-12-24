namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>Reglas sueltas: el orden de todo lo tirado, el error final de un disco que se fue y los ficheros de solo lectura.</summary>
public sealed class LooseRulesScenarios
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Todo lo tirado va en un solo orden, y «Álbum» con la A. En un aislado, que escribe en ese orden.
    [Fact]
    public async Task Everything_thrown_goes_in_one_natural_order()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        string[] names = ["Zoo/z.bin", "Álbum/2.bin", "Álbum/10.bin", "Barco/b.bin", "Cap 2/c.bin", "Cap 10/c.bin"];
        for (var i = 0; i < names.Length; i++)
        {
            src.File(names[i], 1_000 + i, seed: i);
        }

        await using var engine = Engines.Create();
        var usb = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = true });
        engine.PauseAll();
        var job = engine.Copy([.. new[] { "Zoo", "Cap 10", "Barco", "Álbum", "Cap 2" }.Select(f => Path.Combine(src.Path, f))], [usb]);
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (await engine.WorkCountAsync(usb) is var waiting && waiting < names.Length)
        {
            Assert.True(DateTime.UtcNow < limit, $"Solo hay {waiting} en cola: {string.Join(" | ", engine.Seen)}");
            await Task.Delay(5, Ct);
        }
        engine.ResumeAll();
        await job.Completion.WaitAsync(_timeout, Ct);
        Assert.Equal(["Álbum/2.bin", "Álbum/10.bin", "Barco/b.bin", "Cap 2/c.bin", "Cap 10/c.bin", "Zoo/z.bin"],
            engine.Started.Select(p => Path.GetRelativePath(dst.Path, p).Replace('\\', '/')));
    }

    // Un disco que se va puede dar cualquier error, también «lleno»: el fichero espera a que vuelva.
    [Fact]
    public async Task A_final_error_from_a_disk_that_left_is_not_of_the_file()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 3_000_000);
        var away = false;
        var tap = new IoTap
        {
            BeforeWrite = () =>
            {
                if (Volatile.Read(ref away) || _engineIsBack)
                {
                    return Task.CompletedTask;
                }

                Volatile.Write(ref away, true);
                throw new IOException("lleno", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28);
            },
        };
        await using var engine = Engines.Create(new EngineSetup { Tap = tap, DeviceProbeWindow = TimeSpan.FromMilliseconds(50), Unplugged = _ => Volatile.Read(ref away) });
        var target = await engine.AddTargetAsync(dst.Path);
        var job = engine.Copy([file], [target]);
        var limit = DateTime.UtcNow + _timeout;
        while (await engine.IsConnectedAsync(target) && DateTime.UtcNow < limit)
        {
            await Task.Delay(10, Ct);
        }

        Assert.False(await engine.IsConnectedAsync(target));
        Assert.False(job.Completion.IsCompleted);
        _engineIsBack = true;
        Volatile.Write(ref away, false);
        Assert.Equal(new Outcome(1, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        Assertions.SameFile(file, Path.Combine(dst.Path, "a.bin"));
    }

    private volatile bool _engineIsBack;

    // Pequeño y de solo lectura: en Windows se copia de solo lectura, y ya no deja que se le ponga la fecha.
    [Fact]
    public async Task A_small_read_only_file_is_copied()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.txt", 5_000);
        File.SetAttributes(file, FileAttributes.ReadOnly);
        try
        {
            await using var engine = Engines.Create();
            Assert.Equal(new Outcome(1, 0, 0, 0), await engine.Copy([file], [await engine.AddTargetAsync(dst.Path)]).Completion.WaitAsync(_timeout, Ct));
            Assertions.SameFile(file, Path.Combine(dst.Path, "a.txt"));
            Assert.Equal(File.GetLastWriteTimeUtc(file), File.GetLastWriteTimeUtc(Path.Combine(dst.Path, "a.txt")), TimeSpan.FromSeconds(2));
        }
        finally
        {
            foreach (var one in new[] { file, Path.Combine(dst.Path, "a.txt") }.Where(File.Exists))
            {
                File.SetAttributes(one, FileAttributes.Normal);
            }
        }
    }
}
