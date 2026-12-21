namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F5 — Desenchufar y volver a enchufar (plan §5), segunda parte: vuelve en otra ruta (por su marca, o
/// sin ella por su identidad y sus ficheros), a mano, sin adivinar entre dos; la marca de otro arranque;
/// empezar de cero; el alias; los parciales que se fueron con el disco. Del motor viejo:
/// <c>DisconnectTests</c>, <c>SessionMarkerTests</c> y <c>AliasTests</c>.
/// </summary>
public sealed class ReconnectScenarios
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

    private static Guid? MarkerIn(string root)
    {
        var path = Path.Combine(root, Assertions.SessionMarker);
        if (!File.Exists(path)) return null;
        var lines = File.ReadAllLines(path);
        return lines.Length >= 2 && Guid.TryParse(lines[1], out var id) ? id : null;
    }

    /// <summary>
    /// Desde que empieza el fichero número <paramref name="nth"/> de <paramref name="root"/>, su raíz «no
    /// está»; cuando el motor lo da por desconectado, la carpeta se mueve de verdad a <paramref name="movedTo"/>.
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
                    catch (IOException) when (attempt < 200) { await Task.Delay(25, Ct); }
                }
                Volatile.Write(ref _unplugged, 0);
            }, Ct);
            return Task.CompletedTask;
        }
    }

    private static async Task<(IEngineUnderTest Engine, TargetRef Target, Plug Plug)> UnpluggedAsync(
        EngineFactory engines, string root, int nth, string movedTo, TargetSetup? setup = null)
    {
        var plug = new Plug(root, nth, movedTo);
        var engine = engines.Create(new EngineSetup
        {
            SharedChunk = 64 * 1024,
            Unplugged = plug.Unplugged,
            Tap = new IoTap { BeforeWriteTo = plug.BeforeWriteTo },
        });
        plug.Engine = engine;
        plug.Target = await engine.AddTargetAsync(root, setup);
        return (engine, plug.Target, plug);
    }

    // Vuelve con otra letra o punto de montaje: su marca dice que es él, y sigue en la ruta nueva.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task The_same_device_coming_back_with_another_path_is_recognised_by_its_marker(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var b = new TempDir("b");
        using var other = new TempDir("mnt");
        var show = MakeShow(src);
        var newRoot = Path.Combine(other.Path, "H");
        var (engine, tb, plug) = await UnpluggedAsync(engines, b.Path, 2, newRoot);
        await using var _ = engine;

        var job = engine.Copy([show], [tb]);
        await WaitUntilAsync(async () => !await engine.IsConnectedAsync(tb) && !Directory.Exists(b.Path), "b queda desconectado");
        await plug.Moved;

        var again = await engine.AddTargetAsync(newRoot);                   // el cliente lo detecta y lo registra

        Assert.Equal(tb.Handle, again.Handle);                               // misma sesión, no un destino nuevo
        Assert.Equal(new Outcome(6, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assertions.SameTree(show, Path.Combine(newRoot, "Show"));
        Assertions.NoPartials(newRoot);
        Assert.Contains(engine.Seen, e => e is { Kind: "TargetReconnected", Code: "Marker" } && e.Path == newRoot);
    }

    // Sin marca: la identidad necesita todas las claves comunes iguales; si no, se reengancha a mano.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Without_marker_identity_needs_every_common_key_and_otherwise_it_is_reconnected_by_hand(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var b = new TempDir("b");
        using var other = new TempDir("mnt");
        var show = MakeShow(src);
        var newRoot = Path.Combine(other.Path, "H");
        var (engine, tb, plug) = await UnpluggedAsync(engines, b.Path, 3, newRoot,
            new TargetSetup { NoSessionMarker = true, Identity = [("SerialNumber", "AAA"), ("VolumeSerial", "1111")] });
        await using var _ = engine;

        var job = engine.Copy([show], [tb]);
        await WaitUntilAsync(async () => !await engine.IsConnectedAsync(tb) && !Directory.Exists(b.Path), "b queda desconectado");
        await plug.Moved;
        Assert.Null(MarkerIn(newRoot));

        // Mismo número de serie, distinto VolumeSerial: otra memoria. No se reengancha.
        var lookalike = await engine.AddTargetAsync(newRoot,
            new TargetSetup { NoSessionMarker = true, Identity = [("SerialNumber", "AAA"), ("VolumeSerial", "2222")] });
        Assert.NotEqual(tb.Handle, lookalike.Handle);
        Assert.False(await engine.IsConnectedAsync(tb));

        // A mano: el destino nuevo (vacío) sobra y se retira.
        await engine.ReconnectAsync(tb, newRoot);
        Assert.True(await engine.IsConnectedAsync(tb));
        Assert.Equal(new Outcome(6, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assertions.SameTree(show, Path.Combine(newRoot, "Show"));
        Assert.DoesNotContain(lookalike.Handle, await engine.TargetsAsync());
        Assert.Contains(engine.Seen, e => e is { Kind: "TargetReconnected", Code: "Manual" });
    }

    // Sin marca: vuelve por otro puerto (otro DeviceId), mismo VolumeSerial y sus ficheros están: es él.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Without_marker_matching_identity_and_its_files_reattach_automatically(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var b = new TempDir("b");
        using var other = new TempDir("mnt");
        var show = MakeShow(src);
        var newRoot = Path.Combine(other.Path, "H");
        var (engine, tb, plug) = await UnpluggedAsync(engines, b.Path, 3, newRoot,
            new TargetSetup { NoSessionMarker = true, Identity = [("DeviceId", "usb3-id"), ("VolumeSerial", "1111")] });
        await using var _ = engine;

        var job = engine.Copy([show], [tb]);
        await WaitUntilAsync(async () => !await engine.IsConnectedAsync(tb) && !Directory.Exists(b.Path), "b queda desconectado");
        await plug.Moved;

        var again = await engine.AddTargetAsync(newRoot, new TargetSetup { NoSessionMarker = true, Identity = [("VolumeSerial", "1111")] });

        Assert.Equal(tb.Handle, again.Handle);
        Assert.Equal(new Outcome(6, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assertions.SameTree(show, Path.Combine(newRoot, "Show"));
        Assert.Contains(engine.Seen, e => e is { Kind: "TargetReconnected", Code: "Identity" });
    }

    // Una memoria que podría ser la de dos sesiones: no se adivina; entra como nueva y se avisa.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_device_that_could_belong_to_two_sessions_is_not_guessed(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var b1 = new TempDir("b1");
        using var b2 = new TempDir("b2");
        using var other = new TempDir("mnt");
        var x = src.File("x.bin", 200_000, seed: 1);
        var y = src.File("y.bin", 200_000, seed: 2);
        var clone = new TargetSetup { NoSessionMarker = true, Identity = [("SerialNumber", "CLON")] };
        await using var engine = engines.Create(new EngineSetup());
        var t1 = await engine.AddTargetAsync(b1.Path, clone);
        var t2 = await engine.AddTargetAsync(b2.Path, clone);
        await WaitUntilAsync(() => Task.FromResult(engine.Seen.Any(e => e.Kind == "DuplicateIdentity")), "aviso de datos repetidos");   // solo aviso

        await engine.Copy([x], [t1, t2]).Completion.WaitAsync(Timeout, Ct);

        // Se van los dos con trabajo pendiente.
        engine.Pause(t1);
        engine.Pause(t2);
        var job = engine.Copy([y], [t1, t2]);
        await WaitUntilAsync(async () => await engine.WorkCountAsync(t1) == 2 && await engine.WorkCountAsync(t2) == 2, "y planificado");
        Directory.Move(b1.Path, b1.Path + ".fuera");
        Directory.Move(b2.Path, b2.Path + ".fuera");
        engine.Resume(t1);
        engine.Resume(t2);
        await WaitUntilAsync(async () => !await engine.IsConnectedAsync(t1) && !await engine.IsConnectedAsync(t2), "los dos desconectados");

        // Llega una memoria que podría ser cualquiera de los dos: mismos datos y mismo fichero.
        var newRoot = Path.Combine(other.Path, "H");
        Directory.CreateDirectory(newRoot);
        File.Copy(x, Path.Combine(newRoot, "x.bin"));
        var newcomer = await engine.AddTargetAsync(newRoot, clone);

        Assert.NotEqual(t1.Handle, newcomer.Handle);
        Assert.NotEqual(t2.Handle, newcomer.Handle);
        await WaitUntilAsync(() => Task.FromResult(engine.Seen.Any(e => e is { Kind: "ReconnectAmbiguous", Code: "2" })), "aviso de ambigüedad");
        Assert.False(await engine.IsConnectedAsync(t1));
        Assert.False(await engine.IsConnectedAsync(t2));

        engine.Cancel(t1);
        engine.Cancel(t2);
        Assert.Equal(new Outcome(0, 0, 0, 2), await job.Completion.WaitAsync(Timeout, Ct));
        Directory.Delete(b1.Path + ".fuera", recursive: true);
        Directory.Delete(b2.Path + ".fuera", recursive: true);
    }

    // La marca de otro arranque vale un tiempo: dentro, sigue con esa sesión; pasado, entra como nuevo.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_valid_marker_from_another_run_keeps_its_session_and_an_expired_one_does_not(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src, files: 3);
        Guid first;
        await using (var engine = engines.Create(new EngineSetup()))
        {
            var a = await engine.AddTargetAsync(dst.Path);
            await engine.Copy([show], [a]).Completion.WaitAsync(Timeout, Ct);
            first = await engine.SessionAsync(a);
        }
        Assert.Equal(first, MarkerIn(dst.Path));

        await using (var engine = engines.Create(new EngineSetup()))
        {
            var again = await engine.AddTargetAsync(dst.Path);
            Assert.Equal(first, await engine.SessionAsync(again));
            await WaitUntilAsync(() => Task.FromResult(engine.Seen.Any(e => e.Kind == "SessionFound" && e.Code == first.ToString())), "aviso de sesión encontrada");
        }

        // Pasado el plazo (24 h por defecto), entra como nuevo.
        File.SetLastWriteTimeUtc(Path.Combine(dst.Path, Assertions.SessionMarker), DateTime.UtcNow.AddDays(-2));
        await using (var engine = engines.Create(new EngineSetup()))
        {
            var fresh = await engine.AddTargetAsync(dst.Path);
            Assert.NotEqual(first, await engine.SessionAsync(fresh));
        }
    }

    // Empezar de cero: lo entregado se olvida (los ficheros siguen) y la marca se reescribe.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Resetting_the_session_forgets_what_was_delivered_and_rewrites_the_marker(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src, files: 3);
        await using var engine = engines.Create(new EngineSetup());
        var a = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([show], [a]).Completion.WaitAsync(Timeout, Ct);
        var old = await engine.SessionAsync(a);

        var fresh = await engine.ResetSessionAsync(a);

        Assert.NotEqual(old, fresh);
        Assert.Equal(fresh, await engine.SessionAsync(a));
        await WaitUntilAsync(() => Task.FromResult(MarkerIn(dst.Path) == fresh), "la marca se reescribe");
        Assert.Empty(await engine.DeliveredAsync(a));
        Assert.Equal(0, await engine.WorkCountAsync(a));
        Assert.True(File.Exists(Path.Combine(dst.Path, "Show", "e0.bin")));   // los ficheros siguen ahí
    }

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Resetting_the_session_is_refused_while_there_is_work(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = MakeShow(src, files: 3);
        await using var engine = engines.Create(new EngineSetup());
        var a = await engine.AddTargetAsync(dst.Path);
        engine.Pause(a);
        var job = engine.Copy([show], [a]);
        await WaitUntilAsync(async () => await engine.WorkCountAsync(a) == 3, "planificado");

        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.ResetSessionAsync(a));

        engine.Resume(a);
        Assert.Equal(new Outcome(3, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
    }

    // El alias: ninguno por defecto, el que se le da en mayúsculas, y vacío lo quita.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_target_has_no_alias_by_default_and_shows_the_one_it_is_given(EngineFactory engines)
    {
        using var dst = new TempDir("dst");
        await using var engine = engines.Create(new EngineSetup());
        var target = await engine.AddTargetAsync(dst.Path);
        Assert.Null(await engine.AliasAsync(target));

        engine.SetAlias(target, "  Ana ñandú ");
        Assert.Equal("ANA ÑANDÚ", await engine.AliasAsync(target));

        engine.SetAlias(target, "   ");
        Assert.Null(await engine.AliasAsync(target));
    }

    // Se va de golpe con un parcial a medias (no se pudo quitar): al volver, se quita.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_partial_left_on_a_device_that_went_away_is_removed_when_it_comes_back(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var b = new TempDir("b");
        var big = src.File("big.bin", 24 * 1024 * 1024, seed: 3);
        var away = b.Path + ".fuera";
        var writes = 0;
        var unplugged = 0;
        var gone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tap = new IoTap
        {
            BeforeWriteTo = async root =>
            {
                if (root != b.Path) return;
                if (Interlocked.Increment(ref writes) == 2)
                {
                    // Se lo llevan con el parcial abierto: lo que escribe sigue yendo al disco que se fue.
                    Directory.Move(b.Path, away);
                    Volatile.Write(ref unplugged, 1);
                    gone.TrySetResult();
                }
                if (Volatile.Read(ref unplugged) == 1) await Task.Delay(50, Ct);
            },
        };
        await using var engine = engines.Create(new EngineSetup
        {
            SharedChunk = 64 * 1024,
            Tap = tap,
            Unplugged = root => Volatile.Read(ref unplugged) == 1 && root == b.Path,
        });
        var tb = await engine.AddTargetAsync(b.Path, new TargetSetup { Isolated = true });

        var job = engine.Copy([big], [tb]);
        await gone.Task.WaitAsync(Timeout, Ct);
        await WaitUntilAsync(async () => !await engine.IsConnectedAsync(tb), "b queda desconectado");
        await Task.Delay(300, Ct);                                           // el intento cortado ya contestó
        Assert.NotEmpty(Directory.EnumerateFiles(away, "*.xpart", SearchOption.AllDirectories));

        Volatile.Write(ref unplugged, 0);
        Directory.Move(away, b.Path);

        Assert.Equal(new Outcome(1, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        await WaitUntilAsync(() => Task.FromResult(!Directory.EnumerateFiles(b.Path, "*.xpart", SearchOption.AllDirectories).Any()), "sin parciales");
        Assertions.SameFile(big, Path.Combine(b.Path, "big.bin"));
    }
}
