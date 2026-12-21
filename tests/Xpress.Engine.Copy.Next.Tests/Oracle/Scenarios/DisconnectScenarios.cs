namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F5 — Desenchufar y volver a enchufar (plan §5), primera parte: desconectar es una pausa forzada; sus
/// ficheros esperan sin gastar intentos y siguen cuando vuelve, solo si es seguro que es el mismo
/// dispositivo (su marca de sesión). Del motor viejo: <c>DisconnectTests</c> y <c>SessionMarkerTests</c>.
/// Se desenchufa con una sonda que dice que la raíz «no está»; ya desconectado (sin ficheros abiertos),
/// la carpeta se mueve de verdad, y después se devuelve.
/// </summary>
public sealed class DisconnectScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No se cumplió: {what}");
            await Task.Delay(20, Ct);
        }
    }

    private static string MakeShow(TempDir src, int files = 6)
    {
        for (var i = 0; i < files; i++) src.File($"Show/e{i}.bin", 300_000, seed: i);
        return Path.Combine(src.Path, "Show");
    }

    /// <summary>La sesión que dice la marca de una raíz (null: sin marca).</summary>
    private static Guid? MarkerIn(string root)
    {
        var path = Path.Combine(root, Assertions.SessionMarker);
        if (!File.Exists(path)) return null;
        var lines = File.ReadAllLines(path);
        return lines.Length >= 2 && Guid.TryParse(lines[1], out var id) ? id : null;
    }

    /// <summary>
    /// Un desenchufe a voluntad para la raíz <paramref name="root"/>: desde que empieza su fichero número
    /// <paramref name="nth"/>, la raíz «no está»; cuando el motor lo da por desconectado, la carpeta se
    /// mueve de verdad a <paramref name="movedTo"/>.
    /// </summary>
    private sealed class Plug(string root, int nth, string movedTo)
    {
        private int _writes;
        private int _unplugged;

        public IEngineUnderTest? Engine { get; set; }
        public TargetRef? Target { get; set; }
        public Task Moved { get; private set; } = Task.CompletedTask;

        public bool Unplugged(string path) =>
            Volatile.Read(ref _unplugged) == 1 && string.Equals(Path.TrimEndingDirectorySeparator(path), root, StringComparison.Ordinal);

        public Task BeforeWriteTo(string path)
        {
            if (path != root || Interlocked.Increment(ref _writes) != nth) return Task.CompletedTask;
            Volatile.Write(ref _unplugged, 1);
            Moved = Task.Run(async () =>
            {
                while (await Engine!.IsConnectedAsync(Target!)) await Task.Delay(10, Ct);
                for (var attempt = 0; ; attempt++)
                {
                    try { Directory.Move(root, movedTo); break; }
                    catch (IOException) when (attempt < 200) { await Task.Delay(25, Ct); }   // un fichero aún cerrándose
                }
                Volatile.Write(ref _unplugged, 0);
            }, Ct);
            return Task.CompletedTask;
        }
    }

    // Flujo 1 y 2: tirón y vuelve. Los demás siguen; al volver con su marca, sigue donde iba.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task An_unplugged_target_waits_without_spending_retries_and_resumes_when_it_comes_back(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var show = MakeShow(src);
        var away = b.Path + ".fuera";
        var plug = new Plug(b.Path, 3, away);
        await using var engine = engines.Create(new EngineSetup
        {
            SharedChunk = 64 * 1024,
            Unplugged = plug.Unplugged,
            Tap = new IoTap { BeforeWriteTo = plug.BeforeWriteTo },
        });
        plug.Engine = engine;
        var ta = await engine.AddTargetAsync(a.Path);
        var tb = await engine.AddTargetAsync(b.Path);
        plug.Target = tb;

        var job = engine.Copy([show], [ta, tb]);

        await WaitUntilAsync(async () => !await engine.IsConnectedAsync(tb) && !Directory.Exists(b.Path), "b queda desconectado");
        await WaitUntilAsync(async () => (await engine.DeliveredAsync(ta)).Count == 6, "a termina sin esperar a b");
        Assert.False(job.Completion.IsCompleted);
        Assert.DoesNotContain(engine.Seen, e => e.Kind == "FileRetrying");   // la desconexión no gasta intentos
        Assert.Contains(engine.Seen, e => e.Kind == "TargetDisconnected");

        await plug.Moved;
        Directory.Move(away, b.Path);                                         // vuelve en la misma ruta, con su marca

        Assert.Equal(new Outcome(12, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.Contains(engine.Seen, e => e is { Kind: "TargetReconnected", Code: "Marker" });
        Assertions.SameTree(show, Path.Combine(b.Path, "Show"));
        Assertions.NoPartials(b.Path);
        Assert.DoesNotContain(engine.Seen, e => e.Kind == "FileRetrying");
        Assert.Equal(await engine.SessionAsync(tb), MarkerIn(b.Path));       // la marca se queda al terminar
    }

    // Como en Windows de verdad: la escritura falla antes de que la unidad desaparezca. Es una desconexión.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_write_error_that_comes_before_the_device_vanishes_is_a_disconnection(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var b = new TempDir("b");
        var show = MakeShow(src);
        var unplugged = 0;
        var writes = 0;
        var tap = new IoTap
        {
            BeforeWriteTo = root =>
            {
                if (Volatile.Read(ref unplugged) == 1 || Interlocked.Increment(ref writes) != 3) return Task.CompletedTask;
                // El error llega ya; la unidad «desaparece» medio segundo después.
                _ = Task.Run(async () =>
                {
                    await Task.Delay(500, Ct);
                    Volatile.Write(ref unplugged, 1);
                }, Ct);
                throw new IOException("El dispositivo no está listo.");
            },
        };
        await using var engine = engines.Create(new EngineSetup
        {
            SharedChunk = 64 * 1024,
            Tap = tap,
            Unplugged = _ => Volatile.Read(ref unplugged) == 1,
        });
        var tb = await engine.AddTargetAsync(b.Path);

        var job = engine.Copy([show], [tb]);
        await WaitUntilAsync(async () => !await engine.IsConnectedAsync(tb), "b queda desconectado");
        Assert.DoesNotContain(engine.Seen, e => e.Kind is "FileFailed" or "FileRetrying");

        Volatile.Write(ref unplugged, 0);                                    // vuelve, con su marca

        Assert.Equal(new Outcome(6, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.DoesNotContain(engine.Seen, e => e.Kind is "FileFailed" or "FileRetrying");
        Assertions.SameTree(show, Path.Combine(b.Path, "Show"));
        Assertions.NoPartials(b.Path);
    }

    // Un error definitivo falla ya: no se vigila el dispositivo ni se reintenta.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_definitive_error_fails_at_once_even_with_the_device_watch(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var b = new TempDir("b");
        var show = MakeShow(src, files: 2);
        var diskFull = OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28;
        var writes = 0;
        var tap = new IoTap { BeforeWrite = () => Interlocked.Increment(ref writes) == 1 ? throw new IOException("Disco lleno.", diskFull) : Task.CompletedTask };
        await using var engine = engines.Create(new EngineSetup { SharedChunk = 64 * 1024, Tap = tap });
        var tb = await engine.AddTargetAsync(b.Path);

        var job = engine.Copy([show], [tb]);
        Assert.Equal(new Outcome(1, 0, 1, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.DoesNotContain(await job.EventsAsync(), e => e.Kind == "FileRetrying");
        Assert.True(await engine.IsConnectedAsync(tb));
    }

    // Sin trabajo, se nota igual que se fue; vuelve en su ruta con su marca y sigue con su sesión.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task An_idle_target_that_goes_and_comes_back_with_its_marker_keeps_its_session(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src, files: 3);
        await using var engine = engines.Create(new EngineSetup());
        var a = await engine.AddTargetAsync(dst.Path);
        Assert.Equal(new Outcome(3, 0, 0, 0), await engine.Copy([show], [a]).Completion.WaitAsync(Timeout, Ct));

        var away = dst.Path + ".fuera";
        Directory.Move(dst.Path, away);
        await WaitUntilAsync(async () => !await engine.IsConnectedAsync(a), "a se da por desconectado");
        Assert.Equal(3, (await engine.DeliveredAsync(a)).Count);            // su sesión sigue
        Directory.Move(away, dst.Path);

        var again = await engine.AddTargetAsync(dst.Path);
        Assert.Equal(a.Handle, again.Handle);
        Assert.True(await engine.IsConnectedAsync(a));
        Assert.Equal(3, (await engine.DeliveredAsync(a)).Count);
    }

    // Impostor en la misma ruta durante la copia: nunca recibe la sesión de antes.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Another_device_taking_the_same_path_is_never_used_for_the_old_session(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var b = new TempDir("b");
        var show = MakeShow(src);
        var away = b.Path + ".fuera";
        var plug = new Plug(b.Path, 2, away);
        await using var engine = engines.Create(new EngineSetup
        {
            SharedChunk = 64 * 1024,
            Unplugged = plug.Unplugged,
            Tap = new IoTap { BeforeWriteTo = plug.BeforeWriteTo },
        });
        plug.Engine = engine;
        var tb = await engine.AddTargetAsync(b.Path);
        plug.Target = tb;

        var job = engine.Copy([show], [tb]);
        await WaitUntilAsync(async () => !await engine.IsConnectedAsync(tb) && !Directory.Exists(b.Path), "b queda desconectado");
        await plug.Moved;

        Directory.CreateDirectory(b.Path);                                   // otra memoria coge la misma ruta (sin marca)
        await Task.Delay(2500, Ct);                                          // la vigilancia mira cada segundo
        Assert.False(await engine.IsConnectedAsync(tb));
        Assert.False(Directory.Exists(Path.Combine(b.Path, "Show")), "no se escribe lo de otro en esta memoria");

        var newcomer = await engine.AddTargetAsync(b.Path);
        Assert.NotEqual(tb.Handle, newcomer.Handle);

        engine.Cancel(tb);                                                   // la sesión vieja se cancela a mano
        var result = await job.Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(0, result.Failed);
        Assert.True(result.Cancelled > 0);
        Assert.Equal(6, result.Completed + result.Cancelled);
        Directory.Delete(away, recursive: true);
    }

    // Terminada la copia, otra memoria con lo mismo pero sin su marca ocupa la ruta: es otro destino.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Another_device_in_the_same_path_after_finishing_never_gets_the_old_session(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src, files: 3);
        await using var engine = engines.Create(new EngineSetup());
        var a = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([show], [a]).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal(await engine.SessionAsync(a), MarkerIn(dst.Path));

        var away = dst.Path + ".fuera";
        Directory.Move(dst.Path, away);
        Directory.CreateDirectory(dst.Path);
        try
        {
            foreach (var file in Assertions.Files(away))
            {
                var to = Path.Combine(dst.Path, file);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(Path.Combine(away, file), to);
            }
            var b = await engine.AddTargetAsync(dst.Path);

            Assert.NotEqual(a.Handle, b.Handle);
            Assert.NotEqual(await engine.SessionAsync(a), await engine.SessionAsync(b));
            Assert.False(await engine.IsConnectedAsync(a));
            Assert.Empty(await engine.DeliveredAsync(b));
            Assert.Equal(3, (await engine.DeliveredAsync(a)).Count);         // la sesión de antes sigue con lo suyo
        }
        finally { Directory.Delete(away, recursive: true); }
    }

    // La misma memoria en otra ruta, sin marca: no es la de antes (no se adivina).
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_device_with_the_same_files_but_no_marker_is_not_taken_for_the_old_one(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        using var other = new TempDir("other");
        var show = MakeShow(src, files: 3);
        await using var engine = engines.Create(new EngineSetup());
        var a = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([show], [a]).Completion.WaitAsync(Timeout, Ct);

        var away = dst.Path + ".fuera";
        Directory.Move(dst.Path, away);
        Directory.CreateDirectory(dst.Path);
        try
        {
            await WaitUntilAsync(async () => !await engine.IsConnectedAsync(a), "a se da por desconectado");
            foreach (var file in Assertions.Files(away))
            {
                var to = Path.Combine(other.Path, file);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(Path.Combine(away, file), to);
            }
            var b = await engine.AddTargetAsync(other.Path);
            Assert.NotEqual(a.Handle, b.Handle);
            Assert.False(await engine.IsConnectedAsync(a));
        }
        finally { Directory.Delete(away, recursive: true); }
    }

    // La marca se deja antes del primer fichero, se queda al terminar y se puede desactivar.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task The_marker_is_written_before_copying_stays_after_and_can_be_turned_off(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var withMarker = new TempDir("with");
        using var without = new TempDir("without");
        var show = MakeShow(src, files: 3);
        var seen = new System.Collections.Concurrent.ConcurrentBag<bool>();
        var tap = new IoTap
        {
            BeforeWriteTo = root =>
            {
                if (root == withMarker.Path) seen.Add(File.Exists(Path.Combine(root, Assertions.SessionMarker)));
                return Task.CompletedTask;
            },
        };
        await using var engine = engines.Create(new EngineSetup { Tap = tap });
        var t1 = await engine.AddTargetAsync(withMarker.Path);
        var t2 = await engine.AddTargetAsync(without.Path, new TargetSetup { NoSessionMarker = true });

        Assert.Equal(new Outcome(6, 0, 0, 0), await engine.Copy([show], [t1, t2]).Completion.WaitAsync(Timeout, Ct));

        Assert.NotEmpty(seen);
        Assert.All(seen, Assert.True);
        Assert.Equal(await engine.SessionAsync(t1), MarkerIn(withMarker.Path));
        Assert.Null(MarkerIn(without.Path));
    }

    // La marca es del dispositivo: copiar una memoria a otra nunca la copia, ni suelta ni en una carpeta.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_session_marker_is_never_copied(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var usb = new TempDir("usb");
        using var other = new TempDir("other");
        var show = MakeShow(src, files: 3);
        await using var engine = engines.Create(new EngineSetup());
        var a = await engine.AddTargetAsync(usb.Path);
        await engine.Copy([show], [a]).Completion.WaitAsync(Timeout, Ct);
        File.WriteAllText(Path.Combine(show, Assertions.SessionMarker), "otra");

        var b = await engine.AddTargetAsync(other.Path);
        await engine.Copy([usb.Path], [b]).Completion.WaitAsync(Timeout, Ct);   // la memoria entera
        var loose = await engine.Copy([Path.Combine(usb.Path, Assertions.SessionMarker), Path.Combine(show, Assertions.SessionMarker)], [b])
            .Completion.WaitAsync(Timeout, Ct);
        await engine.Copy([show], [b]).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(0, loose.Failed);
        Assert.Equal(await engine.SessionAsync(b), MarkerIn(other.Path));
        Assert.Equal([Path.Combine(other.Path, Assertions.SessionMarker)],
            Directory.EnumerateFiles(other.Path, Assertions.SessionMarker, SearchOption.AllDirectories));
    }
}
