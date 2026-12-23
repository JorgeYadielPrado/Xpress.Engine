using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices.Tests;

/// <summary>Auto-enganche con un proveedor falso y carpetas temporales: nunca toca discos reales.</summary>
public sealed class DeviceAttacherTests
{
    [Fact]
    public async Task Attaches_a_device_when_it_appears_and_only_once()
    {
        using var dir = new TempDir();
        var provider = new FakeProvider();
        await using var engine = CopyEngine.Create();
        var attacher = new DeviceAttacher<DeviceInfo>(engine, new DefaultAttachPolicy(engine, provider));
        var attached = new List<string>();
        attacher.Attached += (d, _) => attached.Add(d.Root);

        attacher.Scan();
        Assert.Empty(engine.Targets);

        provider.Devices.Add(FakeProvider.Device(dir.Path, DeviceKind.External, label: "DATOS"));
        attacher.Scan();
        attacher.Scan();

        var target = Assert.Single(engine.Targets);
        Assert.Equal([dir.Path], attached);
        Assert.Equal("DATOS", target.Labels["name"]);
        Assert.IsType<SharedRead>(target.Config.Read);
    }

    [Fact]
    public async Task Default_policy_skips_the_system_disk_and_isolates_memories()
    {
        using var system = new TempDir();
        using var memory = new TempDir();
        var provider = new FakeProvider();
        provider.Devices.Add(FakeProvider.Device(system.Path, DeviceKind.Boot, isSystem: true));
        provider.Devices.Add(FakeProvider.Device(memory.Path, DeviceKind.Memory));
        await using var engine = CopyEngine.Create();
        var attacher = new DeviceAttacher<DeviceInfo>(engine, new DefaultAttachPolicy(engine, provider));

        attacher.Scan();

        var target = Assert.Single(engine.Targets);
        Assert.Equal(memory.Path, target.Root);
        Assert.IsType<IsolatedRead>(target.Config.Read);
    }

    [Fact]
    public async Task A_failed_attach_is_retried_only_after_unplugging()
    {
        using var dir = new TempDir();
        await using var engine = CopyEngine.Create();
        var policy = new ScriptedPolicy(engine) { Fail = true };
        policy.Devices.Add(dir.Path);
        var attacher = new DeviceAttacher<string>(engine, policy);
        var failures = 0;
        attacher.AttachFailed += (_, e) => { failures++; Assert.IsType<IOException>(e); };

        attacher.Scan();
        attacher.Scan();
        Assert.Equal(1, failures);
        Assert.Equal(1, policy.Attempts);

        policy.Fail = false;
        attacher.Scan();
        Assert.Empty(engine.Targets); // sigue enchufado: no se reintenta

        policy.Devices.Clear();
        attacher.Scan();
        policy.Devices.Add(dir.Path);
        attacher.Scan();
        Assert.Single(engine.Targets);
    }

    [Fact]
    public async Task Recreates_a_deleted_work_folder_while_the_device_stays_mounted()
    {
        using var dir = new TempDir();
        await using var engine = CopyEngine.Create();
        var policy = new ScriptedPolicy(engine) { Folder = "trabajo" };
        policy.Devices.Add(dir.Path);
        var attacher = new DeviceAttacher<string>(engine, policy);
        var restored = 0;
        attacher.FolderRestored += _ => restored++;

        attacher.Scan();
        var work = Path.Combine(dir.Path, "trabajo");
        Assert.True(Directory.Exists(work));

        Directory.Delete(work);
        attacher.Scan();

        Assert.True(Directory.Exists(work));
        Assert.Equal(1, restored);
        Assert.Single(engine.Targets);
    }

    /// <summary>
    /// Un celular no es una carpeta de este equipo: su ruta no se crea con Directory. En Windows salía
    /// en el registro «no se pudo recrear la carpeta (…\\mtp:\\…)» en cada revisión.
    /// </summary>
    [Fact]
    public async Task Never_tries_to_recreate_the_folder_of_a_phone()
    {
        using var dir = new TempDir();
        await using var engine = CopyEngine.Create();
        var phoneRoot = Path.Combine(dir.Path, "phone");   // no existe como carpeta: es un celular
        var policy = new PhonePolicy(engine, dir.Path, phoneRoot);
        var attacher = new DeviceAttacher<string>(engine, policy);
        var failures = new List<Exception>();
        var restored = 0;
        attacher.FolderRestoreFailed += (_, e) => failures.Add(e);
        attacher.FolderRestored += _ => restored++;

        attacher.Scan();
        attacher.Scan();
        attacher.Scan();

        Assert.Single(engine.Targets);
        Assert.Empty(failures);
        Assert.Equal(0, restored);
        Assert.False(Directory.Exists(phoneRoot));
    }

    [Fact]
    public async Task A_phone_that_does_not_let_read_its_marker_is_retried_on_the_next_scan_and_warned_once()
    {
        // Recién conectado, Windows lo tiene ocupado: no se da de alta como nuevo ni se descarta hasta
        // desenchufarlo; la próxima revisión lo intenta otra vez.
        using var dir = new TempDir();
        await using var engine = CopyEngine.Create();
        var phone = new PhoneLike(Path.Combine(dir.Path, "tel")) { Busy = true };
        var attacher = new DeviceAttacher<string>(engine, new BusyPhonePolicy(engine, phone));
        var failures = new List<Exception>();
        attacher.AttachFailed += (_, e) => failures.Add(e);

        attacher.Scan();
        attacher.Scan();
        Assert.Empty(engine.Targets);
        var failure = Assert.Single(failures);
        Assert.Equal(ReasonCode.MarkerUnreadable, EngineErrors.ReasonOf(failure));

        phone.Busy = false;
        attacher.Scan();
        Assert.Single(engine.Targets);
    }

    private sealed class BusyPhonePolicy(CopyEngine engine, PhoneLike phone) : IAttachPolicy<string>
    {
        public IReadOnlyList<string> List() => [phone.Root];
        public string RootOf(string d) => d;
        public bool ShouldAttach(string d) => true;
        public Target Attach(string d) => engine.AddTarget(phone);
    }

    /// <summary>
    /// Si la carpeta no se puede recrear, se sigue intentando pero se avisa una vez: en el registro salía
    /// el mismo error cada 1,5 s durante media hora.
    /// </summary>
    [Fact]
    public async Task A_folder_that_cannot_be_recreated_is_reported_once_not_on_every_scan()
    {
        using var dir = new TempDir();
        await using var engine = CopyEngine.Create();
        var policy = new ScriptedPolicy(engine) { Folder = "trabajo" };
        policy.Devices.Add(dir.Path);
        var attacher = new DeviceAttacher<string>(engine, policy);
        var failures = 0;
        var restored = 0;
        attacher.FolderRestoreFailed += (_, _) => failures++;
        attacher.FolderRestored += _ => restored++;

        attacher.Scan();
        var work = Path.Combine(dir.Path, "trabajo");
        Directory.Delete(work);
        File.WriteAllText(work, "estorbo");   // un fichero con su nombre: la carpeta no se puede crear

        attacher.Scan();
        attacher.Scan();
        attacher.Scan();
        Assert.Equal(1, failures);

        File.Delete(work);
        attacher.Scan();
        Assert.True(Directory.Exists(work));
        Assert.Equal(1, restored);
    }

    /// <summary>
    /// Un celular que el sistema aún lista pero ya no está (se desconecta o reconecta): «no existe el
    /// destino» no lo descarta hasta desenchufarlo; la siguiente revisión lo vuelve a intentar.
    /// </summary>
    [Fact]
    public async Task A_listed_phone_that_is_not_there_yet_is_retried_on_the_next_scan()
    {
        await using var engine = CopyEngine.Create();
        var phone = new PhoneLike("mtp://SERIE/SID-1/") { Present = false };
        var attacher = new DeviceAttacher<string>(engine, new BusyPhonePolicy(engine, phone));
        var failures = new List<Exception>();
        attacher.AttachFailed += (_, e) => failures.Add(e);

        attacher.Scan();
        attacher.Scan();
        var failure = Assert.Single(failures);
        Assert.True(DeviceAttacher<string>.WillRetry(failure));

        phone.Present = true;
        attacher.Scan();
        Assert.Single(engine.Targets);
    }

    [Fact]
    public void A_folder_or_a_disk_failure_is_not_retried_on_its_own()
    {
        Assert.False(DeviceAttacher<string>.WillRetry(new IOException("no se puede escribir")));
    }

    private sealed class PhonePolicy(CopyEngine engine, string device, string phoneRoot) : IAttachPolicy<string>
    {
        public IReadOnlyList<string> List() => [device];
        public string RootOf(string d) => d;
        public bool ShouldAttach(string d) => true;
        public Target Attach(string d) => engine.AddTarget(new PhoneLike(phoneRoot));
    }

    /// <summary>Un destino que no es una carpeta de este equipo (como un celular), en una ruta dada.</summary>
    private sealed class PhoneLike(string root) : ITargetDriver
    {
        public string Root => root;
        public TargetDriverCapabilities Capabilities { get; } = TargetDriverCapabilities.FileSystemDefaults with { FileSystem = false };
        public volatile bool Present = true;
        public bool RootExists() => Present;
        public bool Responds() => Present;
        public long? FreeSpace() => 1L << 30;
        public IReadOnlyList<TargetFileStat?> Stat(IReadOnlyList<string> paths) => [.. paths.Select(_ => (TargetFileStat?)null)];
        public ITargetPart OpenPart(TargetPartRequest request, Action<string>? abandoned = null) => throw new NotSupportedException();
        public bool DeletePart(string path) => false;
        public volatile bool Busy;
        public Guid? ReadMarker() => null;
        public bool TryReadMarker(out Guid? marker) { marker = null; return !Busy; }
        public void WriteMarker(Guid sessionId) { }
        public void DeleteMarker() { }
    }

    [Fact]
    public async Task Does_not_recreate_the_folder_of_an_unplugged_device()
    {
        using var dir = new TempDir();
        await using var engine = CopyEngine.Create();
        var policy = new ScriptedPolicy(engine);
        var device = Path.Combine(dir.Path, "volumen");
        Directory.CreateDirectory(device);
        policy.Devices.Add(device);
        var attacher = new DeviceAttacher<string>(engine, policy);
        attacher.Scan();

        // Sigue en la lista (la revisión del sistema aún no se enteró), pero ya no está montado.
        Directory.Delete(device);
        attacher.Scan();

        Assert.False(Directory.Exists(device));
    }

    [Fact]
    public async Task Scanned_reports_every_device_of_the_scan()
    {
        using var a = new TempDir();
        using var b = new TempDir();
        await using var engine = CopyEngine.Create();
        var policy = new ScriptedPolicy(engine) { Attach = false };
        policy.Devices.AddRange([a.Path, b.Path]);
        var attacher = new DeviceAttacher<string>(engine, policy);
        IReadOnlyList<string>? seen = null;
        attacher.Scanned += devices => seen = devices;

        attacher.Scan();

        Assert.Equal([a.Path, b.Path], seen);
        Assert.Empty(engine.Targets);
    }

    [Fact]
    public async Task Start_scans_until_stopped_and_reports_failures()
    {
        await using var engine = CopyEngine.Create();
        var policy = new ScriptedPolicy(engine) { Throw = true };
        var attacher = new DeviceAttacher<string>(engine, policy);
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        attacher.ScanFailed += e => failed.TrySetResult(e);
        using var stop = new CancellationTokenSource();

        var loop = attacher.Start(stop.Token, TimeSpan.FromMilliseconds(20));
        var error = await failed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await stop.CancelAsync();
        await loop.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.IsType<InvalidOperationException>(error);
    }

    /// <summary>Dispositivos como rutas; engancha (o falla) según se le pida.</summary>
    private sealed class ScriptedPolicy(ICopyEngine engine) : IAttachPolicy<string>
    {
        public List<string> Devices { get; } = [];
        public bool Fail { get; set; }
        public bool Throw { get; set; }
        public bool Attach { get; set; } = true;
        public string? Folder { get; set; }
        public int Attempts { get; private set; }

        public IReadOnlyList<string> List() => Throw ? throw new InvalidOperationException("revisión rota") : [.. Devices];

        public string RootOf(string device) => device;

        public bool ShouldAttach(string device) => Attach;

        Target IAttachPolicy<string>.Attach(string device)
        {
            Attempts++;
            if (Fail) throw new IOException("no se puede escribir");
            var root = Folder is null ? device : Directory.CreateDirectory(Path.Combine(device, Folder)).FullName;
            return engine.AddTarget(root);
        }
    }

    /// <summary>Un error que nadie previó al activar uno falla solo ese: los demás se enganchan, y se vuelve a intentar.</summary>
    [Fact]
    public async Task An_unforeseen_error_in_one_device_does_not_stop_the_others()
    {
        using var bad = new TempDir();
        using var good = new TempDir();
        var provider = new FakeProvider();
        provider.Devices.Add(FakeProvider.Device(bad.Path, DeviceKind.External));
        provider.Devices.Add(FakeProvider.Device(good.Path, DeviceKind.External));
        await using var engine = CopyEngine.Create();
        var policy = new BrokenFor(new DefaultAttachPolicy(engine, provider), bad.Path);
        var attacher = new DeviceAttacher<DeviceInfo>(engine, policy);
        var failures = 0;
        attacher.AttachFailed += (_, _) => failures++;

        attacher.Scan();
        attacher.Scan();
        Assert.Equal([good.Path], engine.Targets.Select(t => t.Root));
        Assert.Equal(1, failures);   // se avisa una vez, no en cada revisión

        policy.IsBroken = false;
        attacher.Scan();
        Assert.Equal(2, engine.Targets.Count);
    }

    private sealed class BrokenFor(IAttachPolicy<DeviceInfo> inner, string root) : IAttachPolicy<DeviceInfo>
    {
        public bool IsBroken { get; set; } = true;
        public IReadOnlyList<DeviceInfo> List() => inner.List();
        public string RootOf(DeviceInfo device) => inner.RootOf(device);
        public bool ShouldAttach(DeviceInfo device) => inner.ShouldAttach(device);
        public Target Attach(DeviceInfo device) => IsBroken && device.Root == root ? throw new InvalidOperationException("roto") : inner.Attach(device);
    }
}
