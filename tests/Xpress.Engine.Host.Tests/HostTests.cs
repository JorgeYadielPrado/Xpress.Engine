using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xpress.Engine.Copy;
using Xpress.Engine.Devices;
using Xpress.Engine.Host.Endpoints;
using Xpress.Engine.Host.Hosting;

namespace Xpress.Engine.Host.Tests;

/// <summary>
/// El host de verdad, en Kestrel en un puerto libre, con sus datos en una carpeta temporal y un
/// proveedor de dispositivos falso: nunca ve los discos del equipo ni sus ajustes.
/// </summary>
public class HostFixture : IAsyncLifetime
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "xhost-tests", Guid.NewGuid().ToString("N"));
    private WebApplication? _app;

    public FakeProvider Devices { get; } = new();
    public HttpClient Http { get; } = new();
    public string DeviceRoot => Path.Combine(_dataDir, "memoria");
    public string DataDir => _dataDir;
    public IServiceProvider Services => _app!.Services;
    public WebApplication App => _app!;

    public virtual async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(DeviceRoot);
        // Los ajustes (y con ellos el diario, el historial y el registro) van a la carpeta temporal.
        Environment.SetEnvironmentVariable("XPRESS_ENGINE_SETTINGS", Path.Combine(_dataDir, "settings.json"));

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddXpressEngine(Configure);
        _app = builder.Build();
        _app.UseCors();
        await _app.StartEngineAsync();
        _app.MapXpressEngine();
        _app.StopEngineOnShutdown();
        await _app.StartAsync();
        Http.BaseAddress = new Uri(_app.Urls.First());
        // La carpeta temporal está en el disco del sistema (en Windows, su unidad; en Mac, la carpeta del
        // usuario), oculto por defecto: sus destinos no saldrían en la foto. Aquí se muestra.
        var catalog = _app.Services.GetRequiredService<Services.DeviceCatalog>();
        if (catalog.Cached().FirstOrDefault(d => d.IsSystem) is { } system)
        {
            _app.Services.GetRequiredService<Services.Settings>().SetVisible([(system.Id, true)], true);
            catalog.Invalidate();
        }
    }

    /// <summary>Cómo se registra el host: por defecto, solo con los dispositivos falsos.</summary>
    protected virtual void Configure(XpressEngineHostOptions o) => o.Devices = Devices;

    public virtual async ValueTask DisposeAsync()
    {
        Http.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
        Environment.SetEnvironmentVariable("XPRESS_ENGINE_SETTINGS", null);
        try { Directory.Delete(_dataDir, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* temporal: el SO la limpiará */ }
    }
}

// Los hosts usan la variable XPRESS_ENGINE_SETTINGS: van de uno en uno.
[Collection("host")]
public sealed class HostTests(HostFixture host) : IClassFixture<HostFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Health_reports_a_healthy_engine()
    {
        var health = await host.Http.GetFromJsonAsync<JsonElement>("/api/health", Ct);

        Assert.True(health.GetProperty("ok").GetBoolean());
        Assert.Equal("Healthy", health.GetProperty("engine").GetProperty("state").GetString());
    }

    [Fact]
    public async Task Snapshot_has_the_shape_the_ui_reads()
    {
        var snapshot = await host.Http.GetFromJsonAsync<JsonElement>("/api/snapshot", Ct);

        foreach (var name in new[] { "targets", "readers", "health", "memoryPreset", "paused", "startedAt" })
            Assert.True(snapshot.TryGetProperty(name, out _), $"falta {name}");
    }

    [Fact]
    public async Task Settings_have_the_documented_defaults_and_reject_unknown_values()
    {
        var settings = await host.Http.GetFromJsonAsync<JsonElement>("/api/settings", Ct);
        Assert.Equal("preserve", settings.GetProperty("diskStructure").GetString());
        Assert.Equal("keepFolder", settings.GetProperty("memoryStructure").GetString());
        Assert.Equal("customFolder", settings.GetProperty("cellStructure").GetString());

        var response = await host.Http.PostAsJsonAsync("/api/settings", new { diskStructure = "nada" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("Estructura desconocida: nada", error.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Auto_mount_is_on_by_default_and_can_be_turned_off()
    {
        var settings = await host.Http.GetFromJsonAsync<JsonElement>("/api/settings", Ct);
        Assert.True(settings.GetProperty("autoMount").GetBoolean());

        try
        {
            (await host.Http.PostAsJsonAsync("/api/settings", new { autoMount = false }, Ct)).EnsureSuccessStatusCode();
            settings = await host.Http.GetFromJsonAsync<JsonElement>("/api/settings", Ct);
            Assert.False(settings.GetProperty("autoMount").GetBoolean());
        }
        finally
        {
            (await host.Http.PostAsJsonAsync("/api/settings", new { autoMount = true }, Ct)).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task Moving_sends_the_source_to_the_bin_by_default_and_can_delete_it()
    {
        var settings = await host.Http.GetFromJsonAsync<JsonElement>("/api/settings", Ct);
        Assert.Equal("recycle", settings.GetProperty("moveRemoval").GetString());

        try
        {
            var saved = await host.Http.PostAsJsonAsync("/api/settings", new { moveRemoval = "delete" }, Ct);
            saved.EnsureSuccessStatusCode();
            settings = await host.Http.GetFromJsonAsync<JsonElement>("/api/settings", Ct);
            Assert.Equal("delete", settings.GetProperty("moveRemoval").GetString());

            var wrong = await host.Http.PostAsJsonAsync("/api/settings", new { moveRemoval = "tirar" }, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        }
        finally
        {
            (await host.Http.PostAsJsonAsync("/api/settings", new { moveRemoval = "recycle" }, Ct)).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public void A_reader_is_named_after_its_device_also_the_system_disk()
    {
        var catalog = host.Services.GetRequiredService<Services.DeviceCatalog>();
        var root = Path.Combine(host.DataDir, "lector-externo");
        Directory.CreateDirectory(root);
        host.Devices.Add(new DeviceInfo("fake-lector", root, "FOTOS", DeviceKind.External, DeviceBus.Usb,
            true, false, "APFS", 64L * 1024 * 1024 * 1024, 32L * 1024 * 1024 * 1024, null, DeviceIdentity.Empty));
        catalog.Invalidate();

        // Un disco externo: el nombre de su dispositivo, como en Destinos.
        var external = catalog.DeviceOf(root);
        Assert.NotNull(external);
        Assert.Equal(external.Name, catalog.ReaderName(root));

        // El disco del sistema: el nombre del dispositivo del sistema, nunca su raíz («/», «C:\»).
        var system = catalog.Cached().Single(d => d.IsSystem);
        var volume = OperatingSystem.IsWindows() ? Path.GetPathRoot(system.Root)! : "/";
        Assert.Equal(system.Name, catalog.ReaderName(volume));
        if (OperatingSystem.IsMacOS()) Assert.Equal(system.Name, catalog.ReaderName("/System/Volumes/Data"));
    }

    [Fact]
    public void The_system_disk_is_its_drive_on_windows_and_the_user_folder_elsewhere()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var volume = OperatingSystem.IsWindows() ? Path.GetPathRoot(home)! : "/";
        var provider = new FakeProvider();
        provider.Add(new DeviceInfo("sistema", volume, "SISTEMA", DeviceKind.Boot, DeviceBus.Nvme,
            false, true, "NTFS", 512L * 1024 * 1024 * 1024, 100L * 1024 * 1024 * 1024, null, DeviceIdentity.Empty));
        var settings = host.Services.GetRequiredService<Services.Settings>();

        var system = Assert.Single(new Services.DeviceScanner(provider).List([], settings), d => d.IsSystem);

        // El mismo Id en los dos casos: los ajustes guardados del disco siguen valiendo.
        Assert.Equal("sistema", system.Id);
        Assert.Equal("boot", system.Kind);
        Assert.False(system.Visible);
        if (OperatingSystem.IsWindows())
        {
            // Como las demás unidades: su etiqueta, su letra y su raíz.
            Assert.Equal(volume, system.Root);
            Assert.Equal($"SISTEMA ({volume.TrimEnd('\\')})", system.Name);
        }
        else
        {
            // «/» no es escribible: se ofrece la carpeta del usuario.
            Assert.Equal(home, system.Root);
        }
    }

    /// <summary>
    /// Un volumen con la etiqueta en blanco y una raíz sin nombre de carpeta (un volumen sin letra) salía
    /// en el registro como « conectado: listo como destino»: nunca sin nombre.
    /// </summary>
    [Fact]
    public void A_device_with_a_blank_label_never_has_an_empty_name()
    {
        var provider = new FakeProvider();
        var root = OperatingSystem.IsWindows() ? @"\\?\Volume{0a1b2c3d-0000-0000-0000-000000000000}\" : "/";
        provider.Add(new DeviceInfo("sin-nombre", root, "  ", DeviceKind.Internal, DeviceBus.Sata,
            false, false, "NTFS", 512L * 1024 * 1024 * 1024, 100L * 1024 * 1024 * 1024, null, DeviceIdentity.Empty));
        var settings = host.Services.GetRequiredService<Services.Settings>();

        var device = Assert.Single(new Services.DeviceScanner(provider).List([], settings), d => d.Id == "sin-nombre");

        Assert.False(string.IsNullOrWhiteSpace(device.Name));
        Assert.Contains(root, device.Name);
    }

    [Fact]
    public async Task A_device_that_appears_is_attached_as_a_target()
    {
        host.Devices.Add(new DeviceInfo("fake-memoria", host.DeviceRoot, "MEMORIA", DeviceKind.Memory, DeviceBus.Usb,
            true, false, "exFAT", 32L * 1024 * 1024 * 1024, 16L * 1024 * 1024 * 1024, null, DeviceIdentity.Empty));

        // El auto-enganche revisa cada 1,5 s.
        JsonElement target = default;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            var snapshot = await host.Http.GetFromJsonAsync<JsonElement>("/api/snapshot", Ct);
            var targets = snapshot.GetProperty("targets");
            // Otros tests pueden añadir destinos propios: se busca el de este dispositivo.
            var mine = targets.EnumerateArray().Where(t => t.ToString().Contains("MEMORIA", StringComparison.Ordinal)).ToList();
            if (mine.Count > 0) { target = mine[0]; break; }
            await Task.Delay(200, Ct);
        }

        Assert.Equal(JsonValueKind.Object, target.ValueKind);
        var devices = await host.Http.GetFromJsonAsync<JsonElement>("/api/devices", Ct);
        var memory = devices.EnumerateArray().Single(d => d.GetProperty("id").GetString() == "fake-memoria");
        Assert.Equal("memory", memory.GetProperty("kind").GetString());
        Assert.Equal("MEMORIA", memory.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Number, memory.GetProperty("targetId").ValueKind);
    }

    [Fact]
    public async Task Engine_settings_have_the_engine_defaults_and_ask_for_a_restart_when_changed()
    {
        var settings = await host.Http.GetFromJsonAsync<JsonElement>("/api/settings", Ct);
        Assert.False(settings.GetProperty("copyEmptyFiles").GetBoolean());
        Assert.Equal(7, settings.GetProperty("sharedChunkMb").GetInt32());
        Assert.Equal(24, settings.GetProperty("sessionValidityHours").GetInt32());
        Assert.True(settings.GetProperty("watchFolders").GetBoolean());
        Assert.True(settings.GetProperty("recordOutsideDeletes").GetBoolean());
        Assert.True(settings.GetProperty("recordOutsideCopies").GetBoolean());
        Assert.Equal("direct", settings.GetProperty("smallFiles").GetString());
        Assert.Equal(1024, settings.GetProperty("smallFileLimitKb").GetInt32());
        Assert.True(settings.GetProperty("verifySize").GetBoolean());
        Assert.True(settings.GetProperty("autoRequeueNoRoom").GetBoolean());
        Assert.False(settings.GetProperty("copyRestartRequired").GetBoolean());

        try
        {
            (await host.Http.PostAsJsonAsync("/api/settings", new { copyEmptyFiles = true }, Ct)).EnsureSuccessStatusCode();
            settings = await host.Http.GetFromJsonAsync<JsonElement>("/api/settings", Ct);
            Assert.True(settings.GetProperty("copyEmptyFiles").GetBoolean());
            Assert.True(settings.GetProperty("copyRestartRequired").GetBoolean());
            (await host.Http.PostAsJsonAsync("/api/settings", new { sessionValidityHours = 72 }, Ct)).EnsureSuccessStatusCode();
            settings = await host.Http.GetFromJsonAsync<JsonElement>("/api/settings", Ct);
            Assert.Equal(72, settings.GetProperty("sessionValidityHours").GetInt32());
            Assert.Equal(TimeSpan.FromHours(72), host.Services.GetRequiredService<Services.Settings>().ApplyCopy(new EngineOptions()).SessionMarkerValidity);

            foreach (var wrong in new object[] { new { smallFiles = "rapido" }, new { smallFileLimitKb = 3 }, new { sharedChunkMb = 64 }, new { sessionValidityHours = 5 } })
                Assert.Equal(HttpStatusCode.BadRequest, (await host.Http.PostAsJsonAsync("/api/settings", wrong, Ct)).StatusCode);
        }
        finally
        {
            (await host.Http.PostAsJsonAsync("/api/settings", new { copyEmptyFiles = false, sessionValidityHours = 24 }, Ct)).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public void Phones_and_memories_never_get_direct_small_file_copy()
    {
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var settings = new Services.Settings { SmallFiles = "direct", SmallFileLimitKb = 2048, VerifySize = false };
        Models.Device Make(string id, string kind)
        {
            var root = Path.Combine(host.DataDir, id);
            Directory.CreateDirectory(root);
            return new Models.Device(id, id, root, 0, 0, "exFAT", false, null, kind, kind, "usb", null, true, true,
                "root", "memory", null, DeviceIdentity.Empty);
        }

        var memory = Services.AutoAttach.Activate(engine, settings, Make("pequenos-memoria", "memory"));
        var cell = Services.AutoAttach.Activate(engine, settings, Make("pequenos-celular", "cell"));
        var disk = Services.AutoAttach.Activate(engine, settings, Make("pequenos-disco", "external"));
        try
        {
            Assert.Equal(SmallFileCopy.Shared, memory.Config.SmallFiles);
            Assert.Equal(SmallFileCopy.Shared, cell.Config.SmallFiles);
            Assert.Equal(SmallFileCopy.Direct, disk.Config.SmallFiles);
            // El resto de ajustes de la copia sí llega a todos.
            Assert.All(new[] { memory, cell, disk }, t =>
            {
                Assert.Equal(2048 * 1024L, t.Config.SmallFileLimit);
                Assert.Equal(VerifyMode.None, t.Config.Verify);
            });
        }
        finally
        {
            foreach (var t in new[] { memory, cell, disk }) t.Cancel();
        }
    }

    [Fact]
    public void A_move_request_resolves_to_the_engine_move_options()
    {
        // Solo se resuelve: no se lanza ninguna copia.
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var resolver = host.Services.GetRequiredService<Services.CopyRequestResolver>();
        var root = Path.Combine(host.DataDir, "destino-mover");
        Directory.CreateDirectory(root);
        var target = engine.AddTarget(root);
        var source = Path.Combine(host.DataDir, "origen.txt");

        var copy = resolver.Resolve(new Models.CopyRequest([source], [target.Id], null), out var error);
        Assert.Null(error);
        Assert.Null(copy!.Options.Move);

        copy = resolver.Resolve(new Models.CopyRequest([source], [target.Id], null, Move: "delete"), out error);
        Assert.Null(error);
        Assert.Equal(SourceRemoval.Delete, copy!.Options.Move!.Removal);
        Assert.True(copy.Options.Move.RemoveEmptyFolders);

        copy = resolver.Resolve(new Models.CopyRequest([source], [target.Id], null, Move: "recycle"), out error);
        Assert.Null(error);
        Assert.Equal(SourceRemoval.Recycle, copy!.Options.Move!.Removal);

        Assert.Null(resolver.Resolve(new Models.CopyRequest([source], [target.Id], null, Move: "tirar"), out error));
        Assert.NotNull(error);
        Assert.Null(resolver.Resolve(new Models.CopyRequest([source], [target.Id], null, Mode: "mirror", Move: "delete"), out error));
        Assert.NotNull(error);
    }

    [Fact]
    public async Task The_log_file_is_written_in_batches_in_order_and_complete_on_flush_and_close()
    {
        var dir = Path.Combine(host.DataDir, "registro-lotes");
        var feed = new Services.EventFeed { LogDir = dir };
        // Desde varios hilos a la vez, como los eventos del engine y las notas del servidor.
        await Task.WhenAll(Enumerable.Range(0, 4).Select(t => Task.Run(() =>
        {
            for (var i = 0; i < 1000; i++) feed.Note($"hilo {t} línea {i}", "ok");
        }, TestContext.Current.CancellationToken)));
        await feed.FlushAsync();
        var file = feed.FileOf(DateOnly.FromDateTime(DateTime.Now))!;
        string[] Lines() { using var r = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)); return r.ReadToEnd().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries); }   // \r\n en Windows

        var lines = Lines();
        Assert.Equal(4000, lines.Length);
        // El mismo orden que en memoria: cada hilo, en el suyo.
        for (var t = 0; t < 4; t++)
            Assert.Equal(Enumerable.Range(0, 1000).Select(i => $"hilo {t} línea {i}"),
                lines.Where(l => l.Contains($"hilo {t} ")).Select(l => l[l.IndexOf("hilo", StringComparison.Ordinal)..]));

        feed.Note("última", "warn");
        await feed.DisposeAsync();
        Assert.EndsWith("última", Lines()[^1]);
        Assert.Equal(4001, Lines().Length);
    }

    [Fact]
    public async Task Deletes_on_the_same_target_queue_up_instead_of_being_refused()
    {
        // Como el Copier: un borrado no espera a que acabe el anterior para pedirse; se encola.
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var deletes = host.Services.GetRequiredService<Services.DeleteService>();
        var root = Path.Combine(host.DataDir, "destino-borrar");
        foreach (var folder in new[] { "uno", "dos", "tres" })
        {
            Directory.CreateDirectory(Path.Combine(root, folder));
            for (var i = 0; i < 500; i++) File.WriteAllBytes(Path.Combine(root, folder, $"f{i}.bin"), [1]);
        }
        var target = engine.AddTarget(root);

        // En Windows la carpeta temporal está en el disco del sistema, y ahí borrar está desactivado
        // por defecto. Lo que se prueba es la cola: se permite y se deja igual.
        var catalog = host.Services.GetRequiredService<Services.DeviceCatalog>();
        var settings = host.Services.GetRequiredService<Services.Settings>();
        var device = catalog.DeviceOf(root);
        if (device is { CanDelete: false }) SetCanDelete(true);
        try
        {
            var outcomes = await Task.WhenAll(
                deletes.DeleteAsync(target, ["uno"]),
                deletes.DeleteAsync(target, ["dos"]),
                deletes.DeleteAsync(target, ["tres"]));

            Assert.All(outcomes, o => Assert.Null(o.Error));
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
            while (Directory.EnumerateDirectories(root).Any() || deletes.StatusOf(target.Id) is not null)
            {
                Assert.True(DateTime.UtcNow < deadline, "Los borrados en cola no terminaron.");
                await Task.Delay(50, Ct);
            }
            Assert.Empty(Directory.EnumerateFileSystemEntries(root));
        }
        finally
        {
            if (device is { CanDelete: false }) SetCanDelete(false);
        }

        void SetCanDelete(bool allowed)
        {
            settings.SetCanDelete([(device!.Id, device.IsSystem)], allowed);
            catalog.Invalidate();
        }
    }

    /// <summary>
    /// Explorador virtual por tipo: encendido en celulares y apagado en discos y memorias por defecto, y
    /// cada tipo trae su lista de carpetas de sistema que no se indexan.
    /// </summary>
    [Fact]
    public void The_virtual_explorer_goes_by_type_and_phones_skip_their_stock_folders()
    {
        var fresh = new Services.Settings();
        Assert.True(fresh.VirtualFor("cell"));
        Assert.False(fresh.VirtualFor("external"));
        Assert.False(fresh.VirtualFor("memory"));
        Assert.Contains("Android", fresh.IndexSkipFor("cell"));
        Assert.Contains("DCIM", fresh.IndexSkipFor("cell"));
        // Discos: las de sistema de este equipo; memorias: las que crean los sistemas.
        Assert.Contains(OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "Library" : "proc", fresh.IndexSkipFor("external"));
        Assert.Contains("System Volume Information", fresh.IndexSkipFor("memory"));
        // Las que no se indexan tampoco se ven en el explorador, en los tres tipos.
        Assert.True(fresh.HideSkipFor("cell"));
        Assert.True(fresh.HideSkipFor("memory"));
        Assert.True(fresh.HideSkipFor("external"));

        // Lo que manda la interfaz se guarda tal cual (limpio); el tipo cambia solo el suyo.
        var settings = host.Services.GetRequiredService<Services.Settings>();
        var (cell, disk, skip, diskSkip) = (settings.VirtualFor("cell"), settings.VirtualFor("external"), settings.IndexSkipFor("cell"), settings.IndexSkipFor("external"));
        var hideCell = settings.HideSkipFor("cell");
        try
        {
            Assert.Null(settings.Apply(new Models.SettingsRequest(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null,
                IndexCellSkip: [" Android ", "/Mis cosas/", "android"], VirtualDisk: true, VirtualCell: false, IndexDiskSkip: ["Juegos"], HideSkipCell: false)));
            Assert.False(settings.HideSkipFor("cell"));
            Assert.True(settings.HideSkipFor("memory"));
            Assert.Equal(["Juegos"], settings.IndexSkipFor("external"));
            Assert.Equal(["Android", "Mis cosas"], settings.IndexSkipFor("cell"));
            Assert.True(settings.VirtualFor("external"));
            Assert.False(settings.VirtualFor("cell"));
            Assert.False(settings.VirtualFor("memory"));
        }
        finally
        {
            settings.Apply(new Models.SettingsRequest(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null,
                IndexCellSkip: [.. skip], VirtualDisk: disk, VirtualCell: cell, IndexDiskSkip: [.. diskSkip], HideSkipCell: hideCell));
        }
    }

    [Fact]
    public void A_target_on_a_whole_system_drive_takes_its_label_and_one_on_the_user_folder_takes_the_folder_name()
    {
        static Models.Device Dev(string root, bool system) => new(root, "Windows (C:)", root, 0, 0, "NTFS", system, null, "hdd", "hdd", "sata", null, true, true,
            "root", "disk", null, DeviceIdentity.Empty);
        var volume = Path.GetPathRoot(host.DataDir)!;   // C:\ en Windows, / en Mac y Linux
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Assert.True(Services.DeviceCatalog.NamesTarget(Dev(volume, system: true), volume));
        Assert.False(Services.DeviceCatalog.NamesTarget(Dev(home, system: true), home));
        Assert.True(Services.DeviceCatalog.NamesTarget(Dev(host.DataDir, system: false), host.DataDir));
        Assert.False(Services.DeviceCatalog.NamesTarget(Dev(volume, system: true), Path.Combine(volume, "Datos")));
    }

    [Fact]
    public async Task Right_click_adds_and_removes_folders_from_the_type_list_without_repeats()
    {
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var settings = host.Services.GetRequiredService<Services.Settings>();
        var root = Path.Combine(host.DataDir, "disco-atajo");
        Directory.CreateDirectory(Path.Combine(root, "Sistema", "Dentro"));
        var target = engine.AddTarget(root);

        var added = await (await host.Http.PostAsJsonAsync($"/api/targets/{target.Id}/index-skip",
            new { paths = new[] { "Sistema", "Sistema/Dentro", "sistema" }, skip = true }, Ct)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct);
        var kind = added.GetProperty("kind").GetString()!;
        try
        {
            // Una sola vez, y lo de dentro de una ya excluida no se añade.
            Assert.Equal(1, added.GetProperty("count").GetInt32());
            Assert.Single(settings.IndexSkipFor(kind), f => f.StartsWith("Sistema", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(0, settings.ChangeSkip(kind, ["Sistema"], skip: true));

            var back = await (await host.Http.PostAsJsonAsync($"/api/targets/{target.Id}/index-skip",
                new { paths = new[] { "SISTEMA" }, skip = false }, Ct)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(1, back.GetProperty("count").GetInt32());
            Assert.DoesNotContain(settings.IndexSkipFor(kind), f => f.Equals("Sistema", StringComparison.OrdinalIgnoreCase));
        }
        finally { settings.ChangeSkip(kind, ["Sistema"], skip: false); }
    }

    [Fact]
    public async Task Browse_hides_the_folders_that_are_not_indexed_and_shows_them_marked_when_asked()
    {
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var root = Path.Combine(host.DataDir, "disco-ocultas");
        Directory.CreateDirectory(Path.Combine(root, "Sistema"));
        Directory.CreateDirectory(Path.Combine(root, "Mio"));
        var target = engine.AddTarget(root, new TargetConfig { IndexSkip = ["Sistema"], HideIndexSkip = true });

        var hidden = await host.Http.GetFromJsonAsync<JsonElement>($"/api/targets/{target.Id}/browse", Ct);
        Assert.Equal(1, hidden.GetProperty("hiddenCount").GetInt32());
        Assert.Equal(["Mio"], hidden.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("name").GetString()));

        var all = await host.Http.GetFromJsonAsync<JsonElement>($"/api/targets/{target.Id}/browse?all=true", Ct);
        var entries = all.GetProperty("entries").EnumerateArray().ToList();
        Assert.Equal(["Mio", "Sistema"], entries.Select(e => e.GetProperty("name").GetString()));
        Assert.True(entries[1].GetProperty("skipped").GetBoolean());
        Assert.False(entries[0].TryGetProperty("skipped", out var none) && none.ValueKind == JsonValueKind.True);
    }

    /// <summary>
    /// Lo borrado desde fuera (el Explorador de Windows) sale de la lista de trabajo: al momento de
    /// copiar, aunque el vigilante del disco aún no haya empezado (se mira al empezar), y pasado un rato.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    public async Task Files_deleted_outside_leave_the_work_list(int waitSeconds)
    {
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var source = Path.Combine(host.DataDir, $"origen-fuera-{waitSeconds}", "Show");
        Directory.CreateDirectory(source);
        for (var i = 0; i < 5; i++) File.WriteAllBytes(Path.Combine(source, $"cap{i}.bin"), new byte[200_000 + i]);
        var root = Path.Combine(host.DataDir, $"memoria-fuera-{waitSeconds}");
        Directory.CreateDirectory(root);
        var target = engine.AddTarget(root);
        await engine.Copy([source], [target]).Completion.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        async Task<int> Done() => (await host.Http.GetFromJsonAsync<JsonElement>($"/api/targets/{target.Id}/work", Ct))
            .EnumerateArray().Count(w => w.GetProperty("state").GetString() == "done");
        Assert.Equal(5, await Done());
        if (waitSeconds > 0) await Task.Delay(TimeSpan.FromSeconds(waitSeconds), Ct);

        foreach (var f in Directory.GetFiles(Path.Combine(root, "Show"))) File.Delete(f);

        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (await Done() > 0 && DateTime.UtcNow < limit) await Task.Delay(100, Ct);
        Assert.Equal(0, await Done());
    }

    [Fact]
    public async Task The_mtp_pause_setting_reaches_only_targets_that_cannot_write_mid_file()
    {
        var settings = await host.Http.GetFromJsonAsync<JsonElement>("/api/settings", Ct);
        Assert.Equal("now", settings.GetProperty("mtpPause").GetString());
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var phoneRoot = Path.Combine(host.DataDir, "telefono-pausa");
        var diskRoot = Path.Combine(host.DataDir, "disco-pausa");
        Directory.CreateDirectory(phoneRoot);
        Directory.CreateDirectory(diskRoot);
        var phone = new SmallDriver(phoneRoot, 1_000_000) { WritesAtOffset = false };
        var disk = new SmallDriver(diskRoot, 1_000_000);
        var store = host.Services.GetRequiredService<Xpress.Engine.Host.Services.Settings>();
        try
        {
            (await host.Http.PostAsJsonAsync("/api/settings", new { mtpPause = "file" }, Ct)).EnsureSuccessStatusCode();
            settings = await host.Http.GetFromJsonAsync<JsonElement>("/api/settings", Ct);
            Assert.Equal("file", settings.GetProperty("mtpPause").GetString());
            // Solo un driver que no escribe a mitad de fichero (MTP) termina el fichero al pausarse.
            Assert.Equal(PauseAt.NextFile, store.PauseFor(phone));
            Assert.Equal(PauseAt.Now, store.PauseFor(disk));
            // Un valor desconocido no cambia nada.
            (await host.Http.PostAsJsonAsync("/api/settings", new { mtpPause = "luego" }, Ct)).EnsureSuccessStatusCode();
            Assert.Equal(PauseAt.NextFile, store.PauseFor(phone));
        }
        finally
        {
            (await host.Http.PostAsJsonAsync("/api/settings", new { mtpPause = "now" }, Ct)).EnsureSuccessStatusCode();
        }
        Assert.Equal(PauseAt.Now, store.PauseFor(phone));
    }

    /// <summary>Una carpeta con capacidad de mentira: el libre es la capacidad menos lo que hay dentro.</summary>
    private sealed class SmallDriver(string root, long capacity) : ITargetDriver
    {
        private readonly FileSystemTargetDriver _inner = new(root);
        public long Capacity { get; set; } = capacity;
        public string Root => _inner.Root;
        public bool WritesAtOffset { get; init; } = true;
        public TargetDriverCapabilities Capabilities => _inner.Capabilities with { WritesAtOffset = WritesAtOffset };
        public bool RootExists() => _inner.RootExists();
        public bool Responds() => _inner.Responds();
        public long? FreeSpace() => Capacity - Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        public IReadOnlyList<TargetFileStat?> Stat(IReadOnlyList<string> paths) => _inner.Stat(paths);
        public ITargetPart OpenPart(TargetPartRequest request, Action<string>? abandoned = null) => _inner.OpenPart(request, abandoned);
        public bool DeletePart(string path) => _inner.DeletePart(path);
        public Guid? ReadMarker() => _inner.ReadMarker();
        public void WriteMarker(Guid sessionId) => _inner.WriteMarker(sessionId);
        public void DeleteMarker() => _inner.DeleteMarker();
    }

    [Fact]
    public async Task No_room_is_listed_counted_requeued_and_cleared_through_the_api()
    {
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var source = Path.Combine(host.DataDir, "origen-nocaben", "Show");
        Directory.CreateDirectory(source);
        File.WriteAllBytes(Path.Combine(source, "1 a.bin"), new byte[100_000]);
        File.WriteAllBytes(Path.Combine(source, "2 b.bin"), new byte[500_000]);
        File.WriteAllBytes(Path.Combine(source, "3 c.bin"), new byte[200_000]);
        var root = Path.Combine(host.DataDir, "destino-nocaben");
        Directory.CreateDirectory(root);
        var driver = new SmallDriver(root, 450_000);
        var target = engine.AddTarget(driver, new TargetConfig { AutoRequeueNoRoom = false });
        await engine.Copy([source], [target]).Completion.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        var work = await host.Http.GetFromJsonAsync<JsonElement>($"/api/targets/{target.Id}/work", Ct);
        var noRoom = work.EnumerateArray().Where(w => w.GetProperty("state").GetString() == "noroom").ToList();
        Assert.Equal(2, noRoom.Count);
        var snapshot = await host.Http.GetFromJsonAsync<JsonElement>("/api/snapshot", Ct);
        var mine = snapshot.GetProperty("targets").EnumerateArray().Single(t => t.GetProperty("id").GetInt32() == target.Id);
        Assert.Equal(2, mine.GetProperty("filesNoRoom").GetInt32());
        Assert.Equal(700_000, mine.GetProperty("bytesNoRoom").GetInt64());
        // Sin trabajo pendiente, el libre al terminar es el de ahora: la capacidad menos lo copiado.
        Assert.Equal(0, mine.GetProperty("bytesRemaining").GetInt64());
        Assert.InRange(mine.GetProperty("freeAfter").GetInt64(), 450_000 - 100_000 - 4_096, 450_000 - 100_000);
        // El libre de ahora es el que mide el engine (no el del sistema leído en vivo).
        Assert.Equal(mine.GetProperty("freeAfter").GetInt64(), mine.GetProperty("freeBytes").GetInt64());

        // Quitar uno (C) y re-encolar el resto (B) con sitio: B se copia.
        var c = noRoom.Single(w => w.GetProperty("path").GetString()!.EndsWith("3 c.bin", StringComparison.Ordinal)).GetProperty("id").GetInt64();
        (await host.Http.PostAsJsonAsync($"/api/targets/{target.Id}/work/remove", new { ids = new[] { c } }, Ct)).EnsureSuccessStatusCode();
        driver.Capacity = 10_000_000;
        var requeue = await host.Http.PostAsJsonAsync($"/api/targets/{target.Id}/work/requeue", new { ids = Array.Empty<long>() }, Ct);
        var answer = await requeue.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(1, answer.GetProperty("requeued").GetInt32());
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!File.Exists(Path.Combine(root, "Show", "2 b.bin")))
        {
            Assert.True(DateTime.UtcNow < deadline, "B no se copió al re-encolarlo.");
            await Task.Delay(50, Ct);
        }
        Assert.Empty(target.WorkList.GetNoRoom());

        // Vaciar: con algo en la lista, sale todo.
        driver.Capacity = 1;
        await engine.Copy([source], [target], new CopyOptions { SkipIdentical = false }).Completion.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        Assert.NotEmpty(target.WorkList.GetNoRoom());
        var cleared = await (await host.Http.PostAsync($"/api/targets/{target.Id}/work/clear-noroom", null, Ct))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(3, cleared.GetProperty("cleared").GetInt32());
        Assert.Empty(target.WorkList.GetNoRoom());
    }

    [Fact]
    public void The_host_plugs_the_system_recycle_bin()
    {
        // Sin papelera, mover a la papelera lanzaría al llamar a Copy; con ella, valida.
        HostAsserts.RecycleBinIsPlugged(host);
    }

    [Fact]
    public async Task Network_shares_are_registered_listed_as_network_devices_and_removed()
    {
        var nas = Path.Combine(host.DataDir, "NAS");
        Directory.CreateDirectory(nas);

        var added = await host.Http.PostAsJsonAsync("/api/network-shares", new { path = nas }, Ct);
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Http.PostAsJsonAsync("/api/network-shares", new { path = nas }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Http.PostAsJsonAsync("/api/network-shares", new { path = "relativa/nas" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Http.PostAsJsonAsync("/api/network-shares", new { path = "smb://nas/series" }, Ct)).StatusCode);
        var file = Path.Combine(host.DataDir, "no-es-carpeta.txt");
        File.WriteAllText(file, "x");
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Http.PostAsJsonAsync("/api/network-shares", new { path = file }, Ct)).StatusCode);

        // La revisión va por detrás: sale en Dispositivos en cuanto responde.
        JsonElement share = default;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (share.ValueKind != JsonValueKind.Object)
        {
            Assert.True(DateTime.UtcNow < deadline, "La carpeta de red no salió en Dispositivos.");
            var devices = await host.Http.GetFromJsonAsync<JsonElement>("/api/devices", Ct);
            share = devices.EnumerateArray().FirstOrDefault(d => d.GetProperty("root").GetString() == nas);
            if (share.ValueKind != JsonValueKind.Object) await Task.Delay(100, Ct);
        }
        Assert.Equal("network", share.GetProperty("kind").GetString());
        Assert.Equal("NAS", share.GetProperty("name").GetString());
        var status = await host.Http.GetFromJsonAsync<JsonElement>("/api/network-shares", Ct);
        Assert.Contains(status.EnumerateArray(), s => s.GetProperty("path").GetString() == nas && s.GetProperty("online").GetBoolean());

        var removed = await host.Http.DeleteAsync($"/api/network-shares?path={Uri.EscapeDataString(nas)}", Ct);
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Http.DeleteAsync($"/api/network-shares?path={Uri.EscapeDataString(nas)}", Ct)).StatusCode);
        status = await host.Http.GetFromJsonAsync<JsonElement>("/api/network-shares", Ct);
        Assert.DoesNotContain(status.EnumerateArray(), s => s.GetProperty("path").GetString() == nas);
    }

    [Fact]
    public void A_target_that_rejects_unbuffered_writes_switches_to_buffered_and_it_is_logged()
    {
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var feed = host.Services.GetRequiredService<Services.EventFeed>();
        var fallback = host.Services.GetRequiredService<Services.WriteModeFallback>();
        var root = Path.Combine(host.DataDir, "nas-sin-bufer");
        Directory.CreateDirectory(root);
        var target = engine.AddTarget(root, new TargetConfig { WriteMode = WriteMode.Unbuffered });
        target.Labels = new Dictionary<string, string> { ["name"] = "NAS-PRUEBA" };
        var before = feed.Since(0).LastOrDefault()?.Seq ?? 0;

        // Lo que hace al llegar un FileFailed con UnbufferedNotSupported (el engine lo prueba con su E/S falsa).
        fallback.Handle(target.Id);

        Assert.Equal(WriteMode.Buffered, target.WriteMode);
        Assert.Contains(feed.Since(before), n => n.Text.Contains("NAS-PRUEBA no admite escritura sin búfer", StringComparison.Ordinal));
        fallback.Handle(target.Id);   // otro fallo tardío: ya está con búfer, solo reintenta
        Assert.Single(feed.Since(before), n => n.Text.Contains("NAS-PRUEBA", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Docs_SeSirvenIncrustadas()
    {
        var index = await host.Http.GetAsync("/docs/index.html", Ct);
        Assert.Equal(HttpStatusCode.OK, index.StatusCode);
        Assert.Equal("text/html", index.Content.Headers.ContentType?.MediaType);
        Assert.Contains("assets/docs.js", await index.Content.ReadAsStringAsync(Ct));

        var css = await host.Http.GetAsync("/docs/assets/docs.css", Ct);
        Assert.Equal(HttpStatusCode.OK, css.StatusCode);
        Assert.Equal("text/css", css.Content.Headers.ContentType?.MediaType);

        var png = await host.Http.GetAsync("/docs/img/destinos.png", Ct);
        Assert.Equal(HttpStatusCode.OK, png.StatusCode);
        Assert.Equal("image/png", png.Content.Headers.ContentType?.MediaType);

        Assert.Equal(HttpStatusCode.NotFound, (await host.Http.GetAsync("/docs/no-existe.html", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("ANA", @"E:\", null, "ANA (E:)")]                       // el alias, con su letra detrás
    [InlineData("DATOS (D:)", @"D:\", null, "DATOS (D:)")]              // la etiqueta ya la trae: no se repite
    [InlineData("Fotos", @"e:\Fotos", null, "Fotos (E:)")]              // una carpeta dentro del disco, también
    [InlineData("Copias · Fotos", @"F:\Copias\Fotos", null, "Copias (F:) · Fotos")]   // detrás de lo que se enseña
    [InlineData("Este Mac", "/Users/ana", null, "Este Mac")]            // sin letra: tal cual
    [InlineData("Pixel 8", "mtp://SERIE/int", null, "Pixel 8")]
    [InlineData("Datos", @"\\servidor\datos", null, "Datos")]
    [InlineData("ANA", @"E:\", @"E:\", "ANA (E:)")]                    // la unidad misma
    [InlineData("Fotos", @"E:\Fotos", @"E:\", "Fotos (E:)")]           // dentro de una unidad: su letra
    // Un volumen montado en una carpeta de C: (en el CI, el disco de prueba en %TEMP%): esa C: no es suya.
    [InlineData("DATOS", @"C:\Temp\xnet\DATOS", @"C:\Temp\xnet\DATOS", "DATOS")]
    public void A_target_name_always_carries_its_drive_letter(string name, string root, string? deviceRoot, string expected) =>
        Assert.Equal(expected, Services.SnapshotBuilder.WithDriveLetter(name, root, deviceRoot));

    /// <summary>
    /// Un disco de otro equipo vive en la carpeta temporal (en Windows, dentro de C:): esa letra no es la
    /// suya. En el CI de Windows salía «DATOS (C:) · PC-A» y los tests de red no lo encontraban.
    /// </summary>
    [Fact]
    public void A_disk_of_another_computer_never_gets_the_letter_of_the_temp_folder() =>
        Assert.Equal("DATOS · PC-A", Services.SnapshotBuilder.WithDriveLetter("DATOS · PC-A",
            Services.Network.RemoteDeviceProvider.RootOf(Guid.NewGuid(), "DATOS")));

    [Fact]
    public void A_file_in_a_target_at_the_root_of_a_disk_resolves()
    {
        // Un destino en la raíz del disco (E:\ en Windows; aquí, la del sistema): sus ficheros se abren.
        // Antes se buscaba el prefijo con el separador repetido y todo salía «ya no existe».
        var root = Path.GetPathRoot(Path.GetTempPath())!;
        Assert.Equal(Path.Combine(root, "Fotos", "a.jpg"), Services.TargetPaths.Inside(root, "Fotos/a.jpg"));
        Assert.Null(Services.TargetPaths.Inside(root, "../a.jpg"));
        // Una carpeta normal sigue igual, y lo de al lado con el mismo comienzo no cuenta como dentro.
        var folder = Path.Combine(root, "destino");
        Assert.Equal(Path.Combine(folder, "a.jpg"), Services.TargetPaths.Inside(folder, "a.jpg"));
        Assert.Null(Services.TargetPaths.Inside(folder, "../destino-otro/a.jpg"));
    }

    [Theory]
    [InlineData("/docs/../Xpress.Engine.Host.dll")]
    [InlineData("/docs/%2e%2e/%2e%2e/settings.json")]
    [InlineData("/docs/..%2f..%2fsettings.json")]
    [InlineData("/docs/assets/../../appsettings.json")]
    public async Task Docs_NingunaRutaSaleDeLaDocumentacion(string path)
    {
        var response = await host.Http.GetAsync(path, Ct);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Docs_AbrirUnaPaginaQueNoExisteEsNotFound()
    {
        var response = await host.Http.PostAsync("/api/docs/open?page=../secreto", null, Ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>
    /// Cada página incrustada tiene su bloque en español y en inglés, y cada enlace interno, imagen
    /// y ancla apunta a algo que existe.
    /// </summary>
    [Fact]
    public void Docs_EnlacesEImagenesExisten()
    {
        var assembly = typeof(DocsEndpoints).Assembly;
        var files = assembly.GetManifestResourceNames().Where(n => n.StartsWith("docs/", StringComparison.Ordinal))
            .ToDictionary(n => n["docs/".Length..].Replace('\\', '/'), n => n);
        string Read(string name)
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(files[name])!);
            return reader.ReadToEnd();
        }
        var pages = files.Keys.Where(f => f.EndsWith(".html", StringComparison.Ordinal) && !f.Contains('/')).ToList();
        Assert.Contains("index.html", pages);
        var ids = pages.ToDictionary(p => p, p => System.Text.RegularExpressions.Regex.Matches(Read(p), "id=\"([^\"]+)\"")
            .Select(m => m.Groups[1].Value).ToHashSet());
        var problems = new List<string>();
        foreach (var page in pages)
        {
            var html = Read(page);
            if (!html.Contains("<div lang=\"es\">") || !html.Contains("<div lang=\"en\">")) problems.Add($"{page}: falta ES o EN");
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html, "(?:href|src)=\"([^\"]+)\""))
            {
                var link = m.Groups[1].Value;
                if (link.StartsWith("http", StringComparison.Ordinal) || link.StartsWith("mailto:", StringComparison.Ordinal)) continue;
                var parts = link.Split('#', 2);
                var target = parts[0].Length == 0 ? page : parts[0];
                if (!files.ContainsKey(target)) { problems.Add($"{page}: {link} no existe"); continue; }
                // Los ids de los h2 sin id explícito los genera docs.js; aquí solo se comprueban los explícitos.
                if (parts.Length == 2 && target.EndsWith(".html", StringComparison.Ordinal) && !ids[target].Contains(parts[1])
                    && !GeneratedIdLooksValid(Read(target), parts[1]))
                    problems.Add($"{page}: {link} no tiene ancla");
            }
        }
        Assert.Empty(problems);
    }

    /// <summary>docs.js da a cada encabezado sin id «idioma-slug»: se comprueba que haya un h2 con ese texto.</summary>
    private static bool GeneratedIdLooksValid(string html, string id)
    {
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html, "<h2>(.*?)</h2>"))
        {
            var text = System.Text.RegularExpressions.Regex.Replace(m.Groups[1].Value, "<[^>]+>", "");
            var slug = System.Text.RegularExpressions.Regex.Replace(
                new string(text.Normalize(System.Text.NormalizationForm.FormD)
                    .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray())
                    .ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            if (id.EndsWith("-" + slug, StringComparison.Ordinal)) return true;
        }
        return false;
    }
}

/// <summary>Proveedor de dispositivos falso: lista lo que el test le ponga (el host lo lee desde otro hilo).</summary>
public sealed class FakeProvider : IDeviceProvider
{
    private readonly Lock _sync = new();
    private readonly List<DeviceInfo> _devices = [];

    public void Add(DeviceInfo device)
    {
        lock (_sync) _devices.Add(device);
    }

    public IReadOnlyList<DeviceInfo> List()
    {
        lock (_sync) return [.. _devices];
    }
}

/// <summary>Comprobaciones que valen para cualquier host de prueba.</summary>
internal static class HostAsserts
{
    /// <summary>
    /// Mover a la papelera valida al llamar a Copy (sin papelera, lanza). El destino se pausa antes
    /// para que no se copie ni se mueva nada de verdad.
    /// </summary>
    public static void RecycleBinIsPlugged(HostFixture host)
    {
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var root = Path.Combine(host.DataDir, $"papelera-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var source = Path.Combine(host.DataDir, $"mover-{Guid.NewGuid():N}.txt");
        File.WriteAllText(source, "no se mueve");
        var target = engine.AddTarget(root);
        target.Pause();
        var job = engine.Copy([source], [target], new CopyOptions { Move = new MoveOptions { Removal = SourceRemoval.Recycle } });
        job.Cancel();
        Assert.True(File.Exists(source));
    }
}
