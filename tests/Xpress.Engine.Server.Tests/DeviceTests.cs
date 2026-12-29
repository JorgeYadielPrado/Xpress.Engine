using System.Text.Json.Nodes;
using Xpress.Engine.Copy.Tests;
using Xpress.Engine.Devices;
using Xpress.Engine.Devices.Tests;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Paths = Xpress.Engine.Copy.Paths;

namespace Xpress.Engine.Server.Tests;

/// <summary>Los dispositivos: se hacen destino solos, con lo que se eligió para cada uno.</summary>
public sealed class DeviceTests : IDisposable
{
    private readonly TempDir _usb = new("usb");
    private readonly TempDir _disk = new("disk");
    private readonly TempDir _src = new("src");

    [Fact]
    public async Task Each_device_that_appears_is_a_target_by_itself()
    {
        await using var server = await TestServer.StartAsync(devices: new FakeDevices().Plug(_usb.Path, label: "CINE").Plug(_disk.Path, DeviceKind.External).Source);
        var devices = await UntilAsync(server, d => d.All(x => x!["target"] is not null));
        Assert.Equal(["CINE", Path.GetFileName(_disk.Path)], devices.Select(d => (string)d!["name"]!));
        Assert.Equal(["CINE", null], devices.Select(d => (string?)d!["label"]));   // sin etiqueta, no se inventa
        var targets = (await server.GetAsync("copy/targets")).Body!.AsArray();
        Assert.Equal([("CINE", "memory", true), (Path.GetFileName(_disk.Path), "external", false)],
            targets.Select(t => ((string)t!["name"]!, (string)t["kind"]!, (bool)t["isIsolated"]!)).OrderByDescending(t => t.Item2));
        Assert.Equal(2, (await server.GetAsync("copy/snapshot")).Body!["devices"]!.AsArray().Count);
    }

    [Fact]
    public async Task What_is_dropped_goes_where_its_kind_says()
    {
        await using var server = await TestServer.StartAsync(devices: new FakeDevices().Plug(_usb.Path).Source);
        var target = (int)(await UntilAsync(server, d => d[0]!["target"] is not null))[0]!["target"]!;
        var file = _src.File("show/a.bin", 10);
        await CopyAsync(new { paths = new[] { Path.GetDirectoryName(file) }, targets = new[] { target } });
        Assert.Equal(["show/a.bin"], Assertions.Files(_usb.Path));

        // Como en un explorador: el fichero queda en la carpeta en la que se suelta.
        await CopyAsync(new { paths = new[] { _src.File("b.bin", 5) }, targets = new[] { target }, into = "Fotos" });
        Assert.Contains("Fotos/b.bin", Assertions.Files(_usb.Path));

        async Task CopyAsync(object request) => await server.FinishedAsync((long)(await server.PostAsync("copy/copies", request)).Body!["id"]!);
    }

    [Fact]
    public async Task What_is_chosen_for_a_device_is_remembered()
    {
        using var data = new TempDir("data");
        var devices = new FakeDevices().Plug(_usb.Path);
        var id = Path.GetFileName(_usb.Path);
        await using (var server = await TestServer.StartAsync(data: data.Path, devices: devices.Source))
        {
            await UntilAsync(server, d => d[0]!["target"] is not null);
            Assert.Equal(200, (await server.PatchAsync($"copy/devices?id={id}", new { alias = "Ana", kind = "external", canDelete = false })).Status);
            Assert.Equal(("ANA", "external"), ((string, string))((string)(await TargetAsync(server))["name"]!, (string)(await TargetAsync(server))["kind"]!));
            Assert.Equal(404, (await server.PatchAsync("copy/devices?id=otro", new { alias = "x" })).Status);
        }
        await using (var server = await TestServer.StartAsync(data: data.Path, devices: devices.Source))
        {
            var device = (await UntilAsync(server, d => d[0]!["target"] is not null))[0]!;
            Assert.Equal(("ANA", "external", "memory", false), ((string)device["alias"]!, (string)device["kind"]!, (string)device["detectedKind"]!, (bool)device["canDelete"]!));
            Assert.False((bool)(await TargetAsync(server))["isIsolated"]!);   // ahora copia como un disco
        }
    }

    // Dos memorias sin número de serie en el mismo puerto: Windows les da el mismo id.
    [Fact]
    public async Task Another_one_with_the_same_id_inherits_nothing()
    {
        var devices = new FakeDevices().Plug(_usb.Path, id: "puerto", serial: "1");
        await using var server = await TestServer.StartAsync(devices: devices.Source);
        await UntilAsync(server, d => d[0]!["target"] is not null);
        await server.PatchAsync("copy/devices?id=puerto", new { alias = "Ana", canDelete = false, canMove = false });

        devices.Unplug(_usb.Path);
        devices.Plug(_disk.Path, id: "puerto", serial: "2");
        var other = (await UntilAsync(server, d => d is [{ } one] && (string)one["root"]! == _disk.Path && one["target"] is not null))[0]!;
        Assert.Equal("puerto#2", (string)other["id"]!);
        Assert.Null(other["alias"]);
        Assert.True((bool)other["canDelete"]! && (bool)other["canMove"]!);

        devices.Unplug(_disk.Path);
        devices.Plug(_usb.Path, id: "puerto", serial: "1");
        await NamedAsync(server, _usb.Path, "ANA");
        var first = await OnlyAsync(server, _usb.Path);
        Assert.Equal(("puerto", false), ((string)first["id"]!, (bool)first["canDelete"]!));
    }

    // Se le pone nombre justo mientras se hace destino: su destino no se entera entonces, pero lo acaba llevando.
    [Fact]
    public async Task One_named_while_it_is_attached_ends_with_its_alias()
    {
        await using var server = await TestServer.StartAsync(devices: new FakeDevices().Plug(_usb.Path, id: "a", serial: "1").Source);
        await NamedAsync(server, _usb.Path, null);
        await server.Aliases.NameAsync(server.Devices.Now[0], "ANA");
        await MarkedAsync(_usb.Path, "ANA");
        await NamedAsync(server, _usb.Path, "ANA");
    }

    [Fact]
    public async Task The_alias_goes_in_its_mark_and_comes_back_if_the_mark_is_deleted()
    {
        using var data = new TempDir("data");
        using var elsewhere = new TempDir("data");
        var devices = new FakeDevices().Plug(_usb.Path, id: "a", serial: "1", disk: "SN");
        await using (var server = await TestServer.StartAsync(data: data.Path, devices: devices.Source))
        {
            await NameAsync(server, "a", "Ana");
            File.Delete(Path.Combine(_usb.Path, Paths.SessionMarker));   // con ella puesta
            await MarkedAsync(_usb.Path, "ANA");
        }

        await using (var other = await TestServer.StartAsync(data: elsewhere.Path, devices: devices.Source))
        {
            await NamedAsync(other, _usb.Path, "ANA");
        }

        File.Delete(Path.Combine(_usb.Path, Paths.SessionMarker));
        await using (var again = await TestServer.StartAsync(data: data.Path, devices: devices.Source))
        {
            await NamedAsync(again, _usb.Path, "ANA");
            await MarkedAsync(_usb.Path, "ANA");
        }
    }

    // Del mismo lote: sin número de serie propio y con el mismo de volumen. No hay con qué saber cuál es.
    [Fact]
    public async Task One_equal_in_everything_does_not_take_the_alias()
    {
        var devices = new FakeDevices().Plug(_usb.Path, id: "puerto", serial: "1");
        await using var server = await TestServer.StartAsync(devices: devices.Source);
        await NameAsync(server, "puerto", "Ana");

        devices.Unplug(_usb.Path);
        devices.Plug(_disk.Path, id: "puerto", serial: "1");
        await NamedAsync(server, _disk.Path, null);
        Assert.Equal("ANA", (string)(await DoubtfulAsync(server))["maybe"]![0]!["alias"]!);   // lo tiene que decir una persona
        await server.PatchAsync("copy/devices?id=puerto", new { alias = "" });
        Assert.Null((await OnlyAsync(server, _disk.Path))["maybe"]);

        devices.Unplug(_disk.Path);
        devices.Plug(_usb.Path, id: "puerto", serial: "1");
        await NamedAsync(server, _usb.Path, "ANA");
    }

    [Theory]
    [InlineData(true, "SN", "SN", true)]   // un disco sigue siendo él
    [InlineData(true, "SN", "OTRO", false)]   // el mismo id con otro número de serie es otro
    [InlineData(true, null, null, false)]
    [InlineData(false, "SN", "SN", false)]   // puede ser el del lector, y dentro otra tarjeta
    [InlineData(false, null, null, false)]
    public async Task Formatted_only_a_disk_keeps_what_was_chosen(bool isDisk, string? before, string? after, bool keeps)
    {
        var kind = isDisk ? DeviceKind.External : DeviceKind.Memory;
        var devices = new FakeDevices().Plug(_usb.Path, kind, id: "a", serial: "1", disk: before);
        await using var server = await TestServer.StartAsync(devices: devices.Source);
        await NameAsync(server, "a", "Ana");
        await server.PatchAsync("copy/devices?id=a", new { canDelete = false });

        devices.Unplug(_usb.Path);
        devices.Plug(_disk.Path, kind, id: "a", serial: "2", disk: after);
        await NamedAsync(server, _disk.Path, keeps ? "ANA" : null);
        Assert.Equal(!keeps, (bool)(await OnlyAsync(server, _disk.Path))["canDelete"]!);
    }

    [Fact]
    public async Task Formatted_somebody_says_which_one_it_is()
    {
        var devices = new FakeDevices().Plug(_usb.Path, id: "a", serial: "1");
        await using var server = await TestServer.StartAsync(devices: devices.Source);
        await NameAsync(server, "a", "Ana");

        // Otra que mide lo suyo no se le parece: en un lector entran tarjetas de todos.
        devices.Unplug(_usb.Path);
        devices.Plug(_src.Path, id: "a", serial: "3", bytes: 5000);
        await NamedAsync(server, _src.Path, null);
        Assert.Null((await OnlyAsync(server, _src.Path))["maybe"]);

        devices.Unplug(_src.Path);
        devices.Plug(_disk.Path, id: "a", serial: "2");
        await NamedAsync(server, _disk.Path, null);
        var doubtful = await DoubtfulAsync(server);
        Assert.Equal(("a#2", "a", "ANA"), ((string)doubtful["id"]!, (string)doubtful["maybe"]![0]!["id"]!, (string)doubtful["maybe"]![0]!["alias"]!));

        await server.PatchAsync("copy/devices?id=a%232", new { alias = "Ana" });
        await MarkedAsync(_disk.Path, "ANA");
        Assert.Null((await OnlyAsync(server, _disk.Path))["maybe"]);

        // Ya se sabe cuál era: no se vuelve a preguntar por ella.
        using var another = new TempDir("usb");
        devices.Unplug(_disk.Path);
        devices.Plug(another.Path, id: "a", serial: "1");
        await NamedAsync(server, another.Path, null);
        Assert.Equal("a#2", (string)Assert.Single((await DoubtfulAsync(server))["maybe"]!.AsArray())!["id"]!);
    }

    // Formateada desde un programa que lo cuenta: es la misma sesión de trabajo, y se sabe cuál es.
    [Fact]
    public async Task Formatted_and_told_it_keeps_its_alias()
    {
        var devices = new FakeDevices().Plug(_usb.Path, id: "a", serial: "1");
        await using var server = await TestServer.StartAsync(devices: devices.Source);
        await NameAsync(server, "a", "Ana");
        var target = (int)(await OnlyAsync(server, _usb.Path))["target"]!;

        File.Delete(Path.Combine(_usb.Path, Paths.SessionMarker));
        await server.PostAsync($"copy/targets/{target}/new-session", new { });
        devices.Swap(_usb.Path, id: "a", serial: "2");
        await MarkedAsync(_usb.Path, "ANA");
        var device = (await UntilAsync(server, d => (string)d[0]!["id"]! == "a#2" && d[0]!["alias"] is not null))[0]!;
        Assert.Equal(("ANA", target, null), ((string)device["alias"]!, (int)device["target"]!, device["maybe"]));
    }

    private static async Task<JsonNode> DoubtfulAsync(TestServer server) => (await UntilAsync(server, d => d[0]!["maybe"] is not null))[0]!;

    // Llena o protegida: el de ahora manda sobre el que dice su marca, y se escribe en cuanto se pueda.
    [Theory]
    [InlineData("Beto", "BETO")]
    [InlineData("", null)]
    public async Task One_that_could_not_be_written_is_not_lost(string alias, string? shown)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Los permisos son otros.");
        using var data = new TempDir("data");
        var devices = new FakeDevices().Plug(_usb.Path, id: "a", serial: "1");
        try
        {
            await using (var server = await TestServer.StartAsync(data: data.Path, devices: devices.Source))
            {
                await NameAsync(server, "a", "Ana");
                Writable(false);
                await server.PatchAsync("copy/devices?id=a", new { alias });
                await NamedAsync(server, _usb.Path, shown);
            }

            Assert.Contains("ANA", Assertions.MarkText(_usb.Path), StringComparison.Ordinal);
            await using (var again = await TestServer.StartAsync(data: data.Path, devices: devices.Source))
            {
                await NamedAsync(again, _usb.Path, shown);
            }

            Writable(true);
            await using var last = await TestServer.StartAsync(data: data.Path, devices: devices.Source);
            await NamedAsync(last, _usb.Path, shown);
            Assert.True(await Task.Run(() => SpinWait.SpinUntil(() => Assertions.MarkText(_usb.Path)?.Contains("ANA", StringComparison.Ordinal) == false, TimeSpan.FromSeconds(10))));
        }
        finally { Writable(true); }

        void Writable(bool can)
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(_usb.Path, UnixFileMode.UserRead | UnixFileMode.UserExecute | (can ? UnixFileMode.UserWrite : 0));
            }
        }
    }

    // Uno que no es destino: nadie mira su marca.
    [Fact]
    public async Task One_that_is_hidden_keeps_its_alias()
    {
        using var data = new TempDir("data");
        var devices = new FakeDevices().Plug(_usb.Path, id: "a", serial: "1");
        await using (var server = await TestServer.StartAsync(data: data.Path, devices: devices.Source))
        {
            await NameAsync(server, "a", "Ana");
            await server.PatchAsync("copy/devices?id=a", new { visible = false });
        }

        await using var again = await TestServer.StartAsync(data: data.Path, devices: devices.Source);
        await UntilAsync(again, d => (string?)d[0]!["alias"] == "ANA" && d[0]!["target"] is null);
    }

    private static async Task NameAsync(TestServer server, string id, string alias)
    {
        await UntilAsync(server, d => d[0]!["target"] is not null);
        await server.PatchAsync($"copy/devices?id={id}", new { alias });
        await MarkedAsync((string)(await server.GetAsync("copy/devices")).Body![0]!["root"]!, alias.ToUpperInvariant());
    }

    private static async Task MarkedAsync(string root, string has) =>
        Assert.True(await Task.Run(() => SpinWait.SpinUntil(() => Assertions.MarkText(root)?.Contains(has, StringComparison.Ordinal) == true, TimeSpan.FromSeconds(15))), $"sin «{has}» en la marca");

    private static async Task<JsonNode> OnlyAsync(TestServer server, string root) =>
        (await UntilAsync(server, d => d is [{ } one] && (string)one["root"]! == root && one["target"] is not null))[0]!;

    /// <summary>Se llama así él y su destino, también en su etiqueta: ahí ya acabó de engancharse.</summary>
    private static async Task NamedAsync(TestServer server, string root, string? alias)
    {
        for (var limit = DateTime.UtcNow.AddSeconds(15); ; await Task.Delay(20, TestContext.Current.CancellationToken))
        {
            var target = (await server.GetAsync("copy/targets")).Body!.AsArray().FirstOrDefault(t => (string)t!["root"]! == root && (bool)t["isConnected"]!);
            // Uno que vuelve trae su etiqueta de antes: hasta que se engancha, él aún no dice cómo se llama.
            if (target?["kind"] is not null && (string?)(await OnlyAsync(server, root))["alias"] is var its && (its is not null || alias is null))
            {
                Assert.Equal(alias, (string?)target["alias"]);
                Assert.Equal(alias, its);
                return;
            }

            Assert.True(DateTime.UtcNow < limit, "no se enganchó");
        }
    }

    // Windows tarda en darle letra: sale por su nombre interno, y luego por la letra.
    [Fact]
    public async Task One_that_changes_its_root_goes_on_being_the_same_target()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Los enlaces piden permisos.");
        var letter = _disk.Path + "-letra";
        Directory.CreateSymbolicLink(letter, _usb.Path);
        try
        {
            var devices = new FakeDevices().Plug(_usb.Path, id: "uno", serial: "1");
            await using var server = await TestServer.StartAsync(devices: devices.Source);
            var target = (int)(await UntilAsync(server, d => d[0]!["target"] is not null))[0]!["target"]!;
            await server.PatchAsync("copy/devices?id=uno", new { alias = "Ana" });
            Assert.True(await Task.Run(() => SpinWait.SpinUntil(() => File.Exists(Path.Combine(_usb.Path, Paths.SessionMarker)), TimeSpan.FromSeconds(10))));

            // Pegar por la letra antes de que se note no hace otro.
            Assert.Equal(target, (int)(await server.PostAsync("copy/targets", new { path = letter })).Body!["id"]!);

            devices.Unplug(_usb.Path);
            devices.Plug(letter, id: "uno", serial: "1");
            var device = (await UntilAsync(server, d => d is [{ } one] && (string)one["root"]! == letter && one["target"] is not null))[0]!;
            Assert.Equal((target, "ANA"), ((int)device["target"]!, (string?)device["alias"]));
            var only = Assert.Single((await server.GetAsync("copy/targets")).Body!.AsArray())!;
            Assert.Equal((letter, true), ((string)only["root"]!, (bool)only["isConnected"]!));
        }
        finally { Directory.Delete(letter); }
    }

    [Fact]
    public async Task A_program_leaves_a_text_on_a_device_and_reads_it_back()
    {
        await using var server = await TestServer.StartAsync(devices: new FakeDevices().Plug(_usb.Path).Plug(_disk.Path, DeviceKind.Boot, system: true).Source);
        var target = (int)(await UntilAsync(server, d => d.Any(x => x!["target"] is not null)))
            .First(d => d!["target"] is not null)!["target"]!;
        var note = $"copy/devices/note?id={Path.GetFileName(_usb.Path)}";

        Assert.True(string.IsNullOrEmpty((string?)(await server.GetAsync(note)).Body!["note"]));
        Assert.Equal(200, (await server.PutAsync(note, new { note = "de Marta" })).Status);
        await server.FinishedAsync((long)(await server.PostAsync("copy/copies", new { paths = new[] { _src.File("a.bin", 5) }, targets = new[] { target } })).Body!["id"]!);

        var read = (await server.GetAsync(note)).Body!;
        Assert.Equal("de Marta", (string)read["note"]!);
        Assert.NotNull(read["session"]);
        Assert.Equal(400, (await server.PutAsync(note, new { note = new string('x', 40_000) })).Status);
        Assert.Equal(409, (await server.PutAsync($"copy/devices/note?id={Path.GetFileName(_disk.Path)}", new { note = "x" })).Status);
        Assert.Equal(404, (await server.GetAsync("copy/devices/note?id=otro")).Status);
    }

    [Fact]
    public async Task The_one_of_the_computer_is_seen_but_is_not_a_target()
    {
        await using var server = await TestServer.StartAsync(devices: new FakeDevices().Plug(_disk.Path, DeviceKind.Boot, system: true).Plug(_usb.Path).Source);
        var devices = await UntilAsync(server, d => d[1]!["target"] is not null);
        Assert.Equal((false, false, true), ((bool)devices[0]!["visible"]!, (bool)devices[0]!["canDelete"]!, (bool)devices[0]!["isSystem"]!));
        Assert.Equal((string)devices[1]!["root"]!, (string)(await TargetAsync(server))["root"]!);
    }

    [Fact]
    public async Task One_that_cannot_be_used_says_why_and_the_others_go_on()
    {
        var gone = Path.Combine(_usb.Path, "no-esta");
        await using var server = await TestServer.StartAsync(devices: new FakeDevices().Plug(gone).Plug(_disk.Path).Source);
        var devices = await UntilAsync(server, d => d[0]!["problem"] is not null && d[1]!["target"] is not null);
        Assert.Null(devices[0]!["target"]);
        Assert.NotEqual("", (string)devices[0]!["problem"]!);
    }

    // Sin nada pendiente sale de la lista al quitarlo; con algo por copiar se queda, esperando a que vuelva.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_that_leaves_is_listed_only_if_it_has_work_and_goes_on_when_it_comes_back(bool work)
    {
        var devices = new FakeDevices().Plug(_usb.Path);
        await using var server = await TestServer.StartAsync(devices: devices.Source);
        var target = (int)(await UntilAsync(server, d => d[0]!["target"] is not null))[0]!["target"]!;
        await server.FinishedAsync(await CopyAsync("a.bin"));
        if (work)
        {
            await server.PostAsync($"copy/targets/{target}/pause");
            await CopyAsync("b.bin");
            await SeenAsync(t => t is [{ } one] && (int)one["files"]!["total"]! == 2);
        }

        var away = _usb.Path + "-fuera";
        devices.Unplug(_usb.Path);
        Directory.Move(_usb.Path, away);
        await SeenAsync(t => work ? t is [{ } one] && (string)one["state"]! == "off" : t.Count == 0);
        Assert.Equal(work ? 1 : 0, (await server.GetAsync("copy/snapshot")).Body!["targets"]!.AsArray().Count);

        Directory.Move(away, _usb.Path);
        devices.Plug(_usb.Path);
        await SeenAsync(t => t is [{ } one] && (bool)one["isConnected"]!);
        Assert.Equal((target, 1), ((int)(await TargetAsync(server))["id"]!, (int)(await TargetAsync(server))["files"]!["done"]!));

        async Task<long> CopyAsync(string name) =>
            (long)(await server.PostAsync("copy/copies", new { paths = new[] { _src.File(name, 10) }, targets = new[] { target } })).Body!["id"]!;

        async Task SeenAsync(Func<JsonArray, bool> ready)
        {
            for (var limit = DateTime.UtcNow.AddSeconds(15); !ready((await server.GetAsync("copy/targets")).Body!.AsArray()); await Task.Delay(20, TestContext.Current.CancellationToken))
            {
                Assert.True(DateTime.UtcNow < limit, "no llegó");
            }
        }
    }

    [Fact]
    public async Task A_phone_is_a_target_and_is_explored_like_a_disk()
    {
        var phone = new FakeMtpPhone();
        var phones = new MtpDeviceProvider(phone, phone) { InfoInterval = TimeSpan.Zero, RetryInterval = TimeSpan.Zero };
        phones.Refresh();
        phone.Put("Fotos/a.jpg", new byte[10]);
        await using var server = await TestServer.StartAsync(devices: new DeviceSource(phones.List, root => DeviceSource.PhoneAt(phones, root)));
        var device = (await UntilAsync(server, d => d[0]!["target"] is not null && d[0]!["ahead"] is not null))[0]!;
        Assert.Equal(("phone", "root"), ((string)device["kind"]!, (string)device["ahead"]!["depth"]!));
        var root = (string)device["root"]!;
        var copied = await server.PostAsync("copy/copies", new { paths = new[] { _src.File("b.bin", 5) }, targets = new[] { (int)device["target"]! }, into = "Fotos" });
        await server.FinishedAsync((long)copied.Body!["id"]!);
        var seen = (await server.GetAsync($"copy/explorer/list?path={Uri.EscapeDataString(root + "Fotos")}")).Body!;
        Assert.Equal(["a.jpg", "b.bin"], seen["entries"]!.AsArray().Select(e => (string)e!["name"]!));
        Assert.Equal(root.TrimEnd('/'), (string)seen["parent"]!);
        await server.PostAsync("copy/explorer/rename", new { path = root + "Fotos/a.jpg", name = "c.jpg" });
        Assert.Contains("Fotos/c.jpg", phone.Files.Keys);

        // Y de él se copia a otro destino.
        using var dst = new TempDir("dst");
        var disk = await server.AddTargetAsync(dst.Path);
        var taken = await server.PostAsync("copy/copies", new { paths = new[] { root + "Fotos" }, targets = new[] { disk } });
        await server.FinishedAsync((long)taken.Body!["id"]!);
        Assert.Equal(phone.Files["Fotos/c.jpg"], File.ReadAllBytes(Path.Combine(dst.Path, "Fotos", "c.jpg")));
        Assert.True(File.Exists(Path.Combine(dst.Path, "Fotos", "b.bin")));
        Assert.True((bool)(await server.GetAsync("copy/recent")).Body!.AsArray()[0]!["isAvailable"]!);   // se puede repetir
        var favorite = (await server.PostAsync("copy/favorites", new { paths = new[] { root + "Fotos" } })).Body!;   // y guardar para otra vez
        Assert.Equal(("Fotos", true), ((string)favorite["name"]!, (bool)favorite["isAvailable"]!));
        Assert.Empty(phone.Violations);
    }

    private static async Task<JsonNode> TargetAsync(TestServer server) => Assert.Single((await server.GetAsync("copy/targets")).Body!.AsArray())!;

    /// <summary>Espera a que los dispositivos estén así.</summary>
    private static async Task<JsonArray> UntilAsync(TestServer server, Func<JsonArray, bool> ready)
    {
        for (var limit = DateTime.UtcNow.AddSeconds(15); DateTime.UtcNow < limit; await Task.Delay(20, TestContext.Current.CancellationToken))
        {
            if ((await server.GetAsync("copy/devices")).Body!.AsArray() is { Count: > 0 } devices && ready(devices))
            {
                return devices;
            }
        }

        throw new TimeoutException();
    }

    public void Dispose()
    {
        _usb.Dispose();
        _disk.Dispose();
        _src.Dispose();
    }
}
