using System.Text.Json.Nodes;
using Xpress.Engine.Copy.Tests;
using Xpress.Engine.Devices;

namespace Xpress.Engine.Server.Tests;

/// <summary>Los favoritos, las tiradas recientes y las carpetas de red.</summary>
public sealed class FavoriteTests : IDisposable
{
    private readonly TempDir _src = new("src");
    private readonly TempDir _usb = new("usb");
    private readonly TempDir _data = new("data");

    [Fact]
    public async Task What_is_copied_often_is_kept_and_copied()
    {
        string[] paths = [_src.File("a.bin", 5), _src.File("b.bin", 6)];
        await using (var server = await TestServer.StartAsync(data: _data.Path))
        {
            var added = (await server.PostAsync("copy/favorites", new { paths })).Body!;
            Assert.Equal(("a.bin y 1 más", true), ((string)added["name"]!, (bool)added["isAvailable"]!));
            Assert.Equal((string)added["id"]!, (string)(await server.PostAsync("copy/favorites", new { paths })).Body!["id"]!);   // no se repite
            await server.PostAsync("copy/favorites", new { paths = new[] { paths[0] }, name = "Uno" });
            await server.PatchAsync($"copy/favorites/{added["id"]}", new { name = "Matriz", index = 1 });

            var target = await server.AddTargetAsync(_usb.Path);
            await CopiedAsync(server, $"copy/favorites/{added["id"]}/copy", new { targets = new[] { target } });
            Assert.Equal(["a.bin", "b.bin"], Assertions.Files(_usb.Path).Order());
            var recent = Assert.Single((await server.GetAsync("copy/recent")).Body!.AsArray())!;
            Assert.Equal(("copy", 2, true), ((string)recent["drop"]!["mode"]!, recent["drop"]!["paths"]!.AsArray().Count, (bool)recent["isAvailable"]!));
        }
        await using (var server = await TestServer.StartAsync(data: _data.Path))
        {
            var all = (await server.GetAsync("copy/favorites")).Body!.AsArray();
            Assert.Equal(["Uno", "Matriz"], all.Select(f => (string)f!["name"]!));
            Assert.NotNull(all[1]!["lastUsed"]);
            Assert.Equal(200, (await server.DeleteAsync($"copy/favorites/{all[0]!["id"]}")).Status);
            Assert.Equal(404, (await server.DeleteAsync($"copy/favorites/{all[0]!["id"]}")).Status);
            var recent = (await server.GetAsync("copy/recent")).Body![0]!["drop"]!["id"];
            Assert.Equal(200, (await server.DeleteAsync($"copy/recent/{recent}")).Status);
            Assert.Empty((await server.GetAsync("copy/recent")).Body!.AsArray());
        }
    }

    [Fact]
    public async Task A_place_is_kept_even_if_its_device_is_hidden()
    {
        await using var server = await TestServer.StartAsync(devices: new FakeDevices().Plug(_usb.Path, DeviceKind.Boot, "PC", system: true).Source);
        while ((await server.GetAsync("copy/devices")).Body!.AsArray().Count == 0)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        var added = (await server.PostAsync("copy/favorites", new { device = Path.GetFileName(_usb.Path), folder = "Fotos/" })).Body!;
        Assert.Equal("Fotos", (string)added["folder"]!);
        await CopiedAsync(server, $"copy/favorites/{added["id"]}/copy", new { paths = new[] { _src.File("a.bin", 5) } });
        Assert.Equal(["Fotos/a.bin"], Assertions.Files(_usb.Path));
        Assert.Equal("FavoriteEmpty", (string)(await server.PostAsync("copy/favorites", new { })).Body!["code"]!);
        Assert.Equal("DeviceNotFound", (string)(await server.PostAsync("copy/favorites", new { device = "otro" })).Body!["code"]!);
    }

    [Fact]
    public async Task A_network_folder_is_a_device_while_it_answers()
    {
        await using var server = await TestServer.StartAsync();
        Assert.Equal("ShareIsAddress", (string)(await server.PostAsync("copy/shares", new { path = "smb://servidor/x" })).Body!["code"]!);
        Assert.Equal("ShareNotFull", (string)(await server.PostAsync("copy/shares", new { path = "x" })).Body!["code"]!);
        Assert.Equal("ShareIsFile", (string)(await server.PostAsync("copy/shares", new { path = _src.File("a.bin", 1) })).Body!["code"]!);
        Assert.Equal(200, (await server.PostAsync("copy/shares", new { path = _usb.Path })).Status);
        Assert.Equal(409, (await server.PostAsync("copy/shares", new { path = _usb.Path })).Status);
        JsonArray devices;
        while ((devices = (await server.GetAsync("copy/devices")).Body!.AsArray()).Count == 0 || devices[0]!["target"] is null)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.Equal("network", (string)devices[0]!["kind"]!);
        Assert.True((bool)(await server.GetAsync("copy/shares")).Body![0]!["isConnected"]!);
        Assert.Empty((await server.DeleteAsync($"copy/shares?path={Uri.EscapeDataString(_usb.Path)}")).Body!.AsArray());
    }

    private static async Task CopiedAsync(TestServer server, string route, object request) => await server.FinishedAsync((long)(await server.PostAsync(route, request)).Body!["id"]!);

    public void Dispose()
    {
        _src.Dispose();
        _usb.Dispose();
        _data.Dispose();
    }
}
