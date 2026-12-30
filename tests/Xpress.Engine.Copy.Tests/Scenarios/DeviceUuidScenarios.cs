namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>
/// Una memoria que se quita a mitad de copia y vuelve es la misma, pase lo que pase fuera: la reconoce su <c>uuid</c>, que no cambia nunca.
/// Se quita y se pone moviendo su carpeta de sitio.
/// </summary>
public sealed class DeviceUuidScenarios : IDisposable
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private readonly TempDir _src = new("src");
    private readonly TempDir _pc = new("pc");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string At(string letter) => Path.Combine(_pc.Path, letter);

    /// <summary>Con un fichero copiado y otro esperando, y ya quitada.</summary>
    private async Task<(CopyTarget Target, CopyJob Left)> PulledHalfwayAsync(CopyEngine engine)
    {
        Directory.CreateDirectory(At("E"));
        var target = await engine.AddTargetAsync(At("E"));
        await engine.Copy([_src.File("antes.bin", 50_000)], [target]).Completion.WaitAsync(_timeout, Ct);
        target.Pause();
        var left = engine.Copy([_src.File("falta.bin", 50_000)], [target]);
        await UntilAsync(async () => await target.WorkCountAsync() > 0, "le falta uno");
        await MoveAsync("E", "fuera");
        await UntilAsync(async () => !await target.IsConnectedAsync(), "se fue");
        return (target, left);
    }

    /// <summary>Vuelve: hay un solo destino, es el de antes y termina lo que le faltaba.</summary>
    private async Task IsBackAsync(CopyEngine engine, CopyTarget target, CopyJob left, string letter)
    {
        await MoveAsync("fuera", letter);
        Assert.Equal(target, await engine.AddTargetAsync(At(letter)));
        Assert.Single((await engine.SnapshotAsync()).Targets);
        target.Resume();
        await left.Completion.WaitAsync(_timeout, Ct);
        Assert.True(File.Exists(Path.Combine(At(letter), "falta.bin")));
    }

    // Allí le cobran y le echan más: empieza otra sesión, que se escribe encima de la de aquí.
    [Fact]
    public async Task Another_shop_with_xpress_wrote_its_own_session()
    {
        await using var here = CopyEngine.Create();
        var (target, left) = await PulledHalfwayAsync(here);

        await using (var there = CopyEngine.Create())
        {
            var its = await there.AddTargetAsync(At("fuera"));
            await its.ResetSessionAsync();
            await there.Copy([_src.File("de-alli.bin", 5_000)], [its]).Completion.WaitAsync(_timeout, Ct);
        }

        await IsBackAsync(here, target, left, "F");
    }

    [Fact]
    public async Task Nothing_happened_to_it()
    {
        await using var here = CopyEngine.Create();
        var (target, left) = await PulledHalfwayAsync(here);
        await IsBackAsync(here, target, left, "E");
    }

    [Fact]
    public async Task Its_session_was_deleted()
    {
        await using var here = CopyEngine.Create();
        var (target, left) = await PulledHalfwayAsync(here);
        File.Delete(Path.Combine(At("fuera"), Paths.SessionMarker));
        await IsBackAsync(here, target, left, "F");
    }

    // La versión de antes no conoce el fichero del uuid: solo escribe la sesión, con su alias.
    [Fact]
    public async Task Another_shop_with_the_version_before_wrote_its_own_session()
    {
        await using var here = CopyEngine.Create();
        var (target, left) = await PulledHalfwayAsync(here);
        target.SetAlias("Pepe");
        var mark = Path.Combine(At("fuera"), Paths.SessionMarker);
        File.SetAttributes(mark, FileAttributes.Normal);
        await File.WriteAllTextAsync(mark, $"XPRESS-COPY-SESSION\n{Guid.NewGuid():D}\tPEDRO\nlo suyo", Ct);

        await IsBackAsync(here, target, left, "F");
        Assert.Equal("PEPE", await target.AliasAsync());
        Assert.Contains("lo suyo", Assertions.MarkText(At("F")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pulled_and_plugged_again_and_again()
    {
        await using var here = CopyEngine.Create();
        var (target, left) = await PulledHalfwayAsync(here);
        for (var i = 0; i < 5; i++)
        {
            await MoveAsync("fuera", $"L{i}");
            Assert.Equal(target, await here.AddTargetAsync(At($"L{i}")));
            await MoveAsync($"L{i}", "fuera");
            await UntilAsync(async () => !await target.IsConnectedAsync(), "se fue");
        }

        await IsBackAsync(here, target, left, "F");
    }

    [Fact]
    public async Task Its_uuid_never_changes()
    {
        Directory.CreateDirectory(At("E"));
        await using var here = CopyEngine.Create();
        var target = await here.AddTargetAsync(At("E"));
        var uuid = await UuidAsync("E");
        await here.Copy([_src.File("a.bin", 5_000)], [target]).Completion.WaitAsync(_timeout, Ct);
        await target.ResetSessionAsync();
        target.SetAlias("Pepe");
        here.Notes.Write(target, "bitácora");
        await UntilAsync(() => Task.FromResult(Assertions.MarkText(At("E"))?.Contains("bitácora", StringComparison.Ordinal) == true), "la nota");

        await using var there = CopyEngine.Create();
        await there.AddTargetAsync(At("E"));
        await UntilAsync(async () => (await there.SnapshotAsync()).Targets[0].Uuid is not null, "allí se sabe");
        Assert.Equal(uuid, (await there.SnapshotAsync()).Targets[0].Uuid);
        Assert.Equal(uuid, await UuidAsync("E"));
        Assert.Equal(["a.bin"], Assertions.Files(At("E")));
        Assert.Equal($"XPRESS-DEVICE\nuuid={uuid:D}\n", await File.ReadAllTextAsync(Path.Combine(At("E"), Paths.DeviceUuid), Ct));
    }

    // Copian todo lo de una, con lo oculto, a otra: son dos, y la segunda recibe el suyo.
    [Theory, InlineData(true), InlineData(false)]
    public async Task One_with_the_files_of_another_is_another(bool together)
    {
        static DeviceData Volume(string serial) => new() { Identity = DeviceIdentity.Of(("VolumeSerial", serial)) };
        Directory.CreateDirectory(At("E"));
        Directory.CreateDirectory(At("F"));
        await using var here = CopyEngine.Create();
        var target = await here.AddTargetAsync(At("E"), new TargetConfig(), Volume("1"));
        var uuid = await UuidAsync("E");
        await UntilAsync(() => Task.FromResult(Assertions.MarkText(At("E")) is not null), "su marca");
        foreach (var file in Directory.GetFiles(At("E")))
        {
            File.Copy(file, Path.Combine(At("F"), Path.GetFileName(file)));
        }

        if (!together)
        {
            await MoveAsync("E", "fuera");
            await UntilAsync(async () => !await target.IsConnectedAsync(), "se fue");
        }

        Assert.NotEqual(target, await here.AddTargetAsync(At("F"), new TargetConfig(), Volume("2")));
        await UntilAsync(async () => await UuidAsync("F") != uuid, "recibe el suyo");
    }

    // El servicio se reinicia con ella fuera, y vuelve con la sesión de otro negocio.
    [Theory, InlineData(true), InlineData(false)]
    public async Task After_a_restart_it_goes_on(bool isThere)
    {
        using var data = new TempDir("data");
        var journal = Path.Combine(data.Path, "session.json");
        await using (var before = CopyEngine.Create(new EngineOptions { JournalPath = journal }))
        {
            await PulledHalfwayAsync(before);
        }

        var saved = SavedSession.Read(journal)!;
        Assert.NotNull(Assert.Single(saved.Targets).Uuid);
        var mark = Path.Combine(At("fuera"), Paths.SessionMarker);
        File.SetAttributes(mark, FileAttributes.Normal);
        await File.WriteAllTextAsync(mark, $"XPRESS-COPY-SESSION\n{Guid.NewGuid():D}\n", Ct);
        await MoveAsync("fuera", "F");

        await using var after = CopyEngine.Create();
        if (isThere)
        {
            await after.AddTargetAsync(At("F"));
        }

        var jobs = await after.RestoreAsync(saved);
        await after.AddTargetAsync(At("F"));
        await jobs[0].Completion.WaitAsync(_timeout, Ct);
        Assert.Single((await after.SnapshotAsync()).Targets);
        Assert.True(File.Exists(Path.Combine(At("F"), "falta.bin")));
    }

    private async Task<Guid?> UuidAsync(string letter)
    {
        Guid? uuid = null;
        await UntilAsync(() => Task.FromResult((uuid = DiskUuid.Read(At(letter))) is not null), "su uuid");
        return uuid;
    }

    /// <summary>
    /// Quitarla o ponerla es mover su carpeta. Windows no deja mientras se escribe algo dentro, así que se espera a que
    /// quede libre; si el motor la dejara cogida, falla.
    /// </summary>
    private Task MoveAsync(string from, string to) => UntilAsync(() => Task.FromResult(Moved(At(from), At(to))), $"mover {from} a {to}");

    private static bool Moved(string from, string to)
    {
        try
        {
            Directory.Move(from, to);
            return true;
        }
        catch (IOException) when (OperatingSystem.IsWindows() && Directory.Exists(from) && !Directory.Exists(to))
        {
            return false;
        }
    }

    private static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        for (var limit = DateTime.UtcNow + _timeout; !await condition(); await Task.Delay(20, Ct))
        {
            Assert.True(DateTime.UtcNow < limit, $"No se cumplió: {what}");
        }
    }

    public void Dispose()
    {
        _src.Dispose();
        _pc.Dispose();
    }
}
