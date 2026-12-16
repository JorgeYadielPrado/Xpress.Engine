using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xpress.Engine.Copy;
using Xpress.Engine.Devices;
using Xpress.Engine.Host.Hosting;
using Xpress.Engine.Platform;

namespace Xpress.Engine.Host.Tests;

/// <summary>Favoritos (de origen y de destino) y tiradas recientes por HTTP y por el pipe de la shell.</summary>
[Collection("host")]
public sealed class FavoriteTests(HostFixture host) : IClassFixture<HostFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Folder(string name)
    {
        var path = Path.Combine(host.DataDir, $"{name}-{Guid.NewGuid():N}"[..(name.Length + 9)]);
        Directory.CreateDirectory(path);
        return path;
    }

    private static string Show(string parent)
    {
        var show = Path.Combine(parent, "Serie");
        Directory.CreateDirectory(Path.Combine(show, "T1"));
        File.WriteAllBytes(Path.Combine(show, "T1", "e1.bin"), [.. Enumerable.Range(0, 40_000).Select(i => (byte)i)]);
        File.WriteAllBytes(Path.Combine(show, "e2.bin"), [.. Enumerable.Range(0, 30_000).Select(i => (byte)(i * 7))]);
        return show;
    }

    private async Task<JsonElement> AddAsync(object body)
    {
        var response = await host.Http.PostAsJsonAsync("/api/favorites", body, Ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task WaitForAsync(Func<bool> done)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, "no terminó a tiempo");
            await Task.Delay(50, Ct);
        }
    }

    /// <summary>
    /// Todo lo de la serie está en <paramref name="root"/>, idéntico, bajo su carpeta «Serie». Dónde
    /// queda esa carpeta lo decide la estructura del tipo de disco (la carpeta temporal es del sistema).
    /// </summary>
    private static bool Copied(string show, string root)
    {
        var there = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToList();
        if (there.Any(f => f.EndsWith(".xpart", StringComparison.Ordinal))) return false;
        return Directory.EnumerateFiles(show, "*", SearchOption.AllDirectories).All(f =>
        {
            var tail = Path.DirectorySeparatorChar + Path.Combine("Serie", Path.GetRelativePath(show, f));
            return there.Any(t => t.EndsWith(tail, StringComparison.Ordinal) && File.ReadAllBytes(t).AsSpan().SequenceEqual(File.ReadAllBytes(f)));
        });
    }

    [Fact]
    public async Task A_source_favorite_is_saved_renamed_moved_and_deleted_and_survives_a_restart()
    {
        var show = Show(Folder("src"));
        var other = Show(Folder("src2"));

        var a = await AddAsync(new { kind = "source", paths = new[] { show } });
        var b = await AddAsync(new { kind = "source", paths = new[] { other }, name = "Otra" });
        Assert.Equal("Serie", a.GetProperty("name").GetString());
        Assert.True(a.GetProperty("available").GetBoolean());
        // Lo mismo dos veces es el mismo favorito.
        Assert.Equal(a.GetProperty("id").GetString(), (await AddAsync(new { kind = "source", paths = new[] { show } })).GetProperty("id").GetString());

        var idA = a.GetProperty("id").GetString()!;
        var idB = b.GetProperty("id").GetString()!;
        var renamed = await host.Http.PatchAsJsonAsync($"/api/favorites/{idA}", new { name = "Matriz", index = 99 }, Ct);
        renamed.EnsureSuccessStatusCode();

        var list = await host.Http.GetFromJsonAsync<JsonElement[]>("/api/favorites", Ct);
        var mine = list!.Where(f => f.GetProperty("id").GetString() is { } id && (id == idA || id == idB)).ToList();
        Assert.Equal([idB, idA], mine.Select(f => f.GetProperty("id").GetString()));
        Assert.Equal("Matriz", mine[1].GetProperty("name").GetString());

        // En disco: otro proceso (otro arranque) lo lee igual.
        var reloaded = new Services.Favorites(Services.Settings.DataDir).List();
        Assert.Contains(reloaded, f => f.Id == idA && f.Name == "Matriz");

        Assert.Equal(HttpStatusCode.OK, (await host.Http.DeleteAsync($"/api/favorites/{idA}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Http.DeleteAsync($"/api/favorites/{idA}", Ct)).StatusCode);
        await host.Http.DeleteAsync($"/api/favorites/{idB}", Ct);
    }

    [Fact]
    public async Task A_missing_source_or_unknown_device_is_refused_with_its_code()
    {
        var missing = await host.Http.PostAsJsonAsync("/api/favorites", new { kind = "source", paths = new[] { Path.Combine(host.DataDir, "no-existe") } }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal("FavoriteSourceMissing", (await missing.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());

        var device = await host.Http.PostAsJsonAsync("/api/favorites", new { kind = "target", deviceId = "no-existe" }, Ct);
        Assert.Equal("FavoriteNoDevice", (await device.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());

        var gone = await host.Http.PostAsJsonAsync("/api/favorites/nada/copy", new { }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Equal("FavoriteGone", (await gone.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_source_favorite_copies_only_what_each_target_lacks_and_never_deletes()
    {
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var show = Show(Folder("src"));
        var one = Folder("uno");
        var two = Folder("dos");
        // El segundo ya tiene algo suyo que no está en la matriz: copiar nunca lo toca.
        File.WriteAllText(Path.Combine(two, "mio.txt"), "no se borra");
        var t1 = engine.AddTarget(one);
        var t2 = engine.AddTarget(two);
        try
        {
            var id = (await AddAsync(new { kind = "source", paths = new[] { show } })).GetProperty("id").GetString()!;

            var before = await (await host.Http.PostAsJsonAsync($"/api/favorites/{id}/preview", new { targetIds = new[] { t1.Id, t2.Id } }, Ct))
                .Content.ReadFromJsonAsync<JsonElement[]>(Ct);
            Assert.All(before!, p => Assert.Equal(2, p.GetProperty("copyCount").GetInt32()));
            Assert.All(before!, p => Assert.Equal(0, p.GetProperty("deleteCount").GetInt32()));

            (await host.Http.PostAsJsonAsync($"/api/favorites/{id}/copy", new { targetIds = new[] { t1.Id, t2.Id } }, Ct)).EnsureSuccessStatusCode();
            await WaitForAsync(() => Copied(show, one) && Copied(show, two));
            Assert.True(File.Exists(Path.Combine(two, "mio.txt")));

            // Ya lo tienen todo: la vista previa no ve nada que copiar.
            var after = await (await host.Http.PostAsJsonAsync($"/api/favorites/{id}/preview", new { targetIds = new[] { t1.Id, t2.Id } }, Ct))
                .Content.ReadFromJsonAsync<JsonElement[]>(Ct);
            Assert.All(after!, p => Assert.Equal(0, p.GetProperty("copyCount").GetInt32()));

            // Usado: tiene fecha y la tirada sale en Recientes.
            var favorite = (await host.Http.GetFromJsonAsync<JsonElement[]>("/api/favorites", Ct))!.Single(f => f.GetProperty("id").GetString() == id);
            Assert.NotEqual(JsonValueKind.Null, favorite.GetProperty("lastUsed").ValueKind);
            var recent = (await host.Http.GetFromJsonAsync<JsonElement[]>("/api/recent?limit=5", Ct))!.First();
            Assert.Equal([show], recent.GetProperty("paths").EnumerateArray().Select(p => p.GetString()));
            Assert.Equal("copy", recent.GetProperty("mode").GetString());
            Assert.Equal(2, recent.GetProperty("targets").GetArrayLength());
            await host.Http.DeleteAsync($"/api/favorites/{id}", Ct);
        }
        finally
        {
            t1.Pause();   // el engine es de esta clase: los destinos de prueba se quedan quietos
            t2.Pause();
        }
    }

    [Fact]
    public async Task A_target_favorite_with_a_folder_receives_what_is_sent_to_it()
    {
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var catalog = host.Services.GetRequiredService<Services.DeviceCatalog>();
        var root = Folder("usb");
        Directory.CreateDirectory(Path.Combine(root, "Clientes"));
        var deviceId = $"fav-{Guid.NewGuid():N}";
        host.Devices.Add(new DeviceInfo(deviceId, root, "USB FAV", DeviceKind.External, DeviceBus.Usb,
            true, false, "exFAT", 64L * 1024 * 1024 * 1024, 32L * 1024 * 1024 * 1024, null, DeviceIdentity.Empty));
        catalog.Invalidate();
        var show = Show(Folder("src"));

        var favorite = await AddAsync(new { kind = "target", deviceId, folder = "Clientes" });
        Assert.Equal("target", favorite.GetProperty("kind").GetString());
        Assert.Equal("Clientes", favorite.GetProperty("folder").GetString());
        var id = favorite.GetProperty("id").GetString()!;

        (await host.Http.PostAsJsonAsync($"/api/favorites/{id}/copy", new { paths = new[] { show } }, Ct)).EnsureSuccessStatusCode();
        await WaitForAsync(() => Copied(show, Path.Combine(root, "Clientes")));

        Assert.Single(engine.Targets, t => DevicePaths.IsUnder(root, t.Root) && DevicePaths.IsUnder(t.Root, root)).Pause();
        await host.Http.DeleteAsync($"/api/favorites/{id}", Ct);
    }

    [Fact]
    public async Task A_copy_from_the_window_shows_up_in_recent()
    {
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var show = Show(Folder("src"));
        var dst = Folder("reciente");
        var target = engine.AddTarget(dst);
        try
        {
            (await host.Http.PostAsJsonAsync("/api/copy", new { paths = new[] { show }, targetIds = new[] { target.Id } }, Ct)).EnsureSuccessStatusCode();
            var recent = (await host.Http.GetFromJsonAsync<JsonElement[]>("/api/recent", Ct))!.First();
            Assert.Equal("Serie", recent.GetProperty("name").GetString());
            Assert.True(recent.GetProperty("available").GetBoolean());
            Assert.False(recent.GetProperty("moved").GetBoolean());
            await WaitForAsync(() => Copied(show, dst));

            var id = recent.GetProperty("id").GetString()!;
            Assert.Equal(HttpStatusCode.OK, (await host.Http.DeleteAsync($"/api/recent/{id}", Ct)).StatusCode);
            Assert.DoesNotContain((await host.Http.GetFromJsonAsync<JsonElement[]>("/api/recent", Ct))!, r => r.GetProperty("id").GetString() == id);
        }
        finally
        {
            target.Pause();
        }
    }

    [Fact]
    public void The_same_paths_sent_again_are_one_recent_at_the_top_with_the_last_targets()
    {
        var recents = new Services.Recents(Folder("datos"));
        Services.RecentData Sent(string id, string[] paths, string to, string mode = "copy") =>
            new(id, DateTime.UtcNow, paths, [new Services.RecentTarget(null, to)], mode, false, null, false, false);

        recents.Add(Sent("1", ["/a", "/b"], "USB"));
        recents.Add(Sent("2", ["/c"], "USB"));
        recents.Add(Sent("3", ["/b", "/a"], "SSD", "mirror"));   // lo mismo, en otro orden, a otro sitio y de otra forma

        var list = recents.List(10);
        Assert.Equal(["3", "2"], list.Select(r => r.Id));
        Assert.Equal("SSD", Assert.Single(list[0].Targets).Name);
        Assert.Equal("mirror", list[0].Mode);
    }

    [Fact]
    public async Task The_shell_can_add_a_favorite_through_the_pipe()
    {
        var pipe = "xp-" + Guid.NewGuid().ToString("N")[..8];
        host.App.StartShellPipe(pipe);
        var show = Show(Folder("shell"));

        var reply = JsonDocument.Parse(await CopyPipe.SendAsync(pipe, new PipeCopy([show], null) { Favorite = true }, Ct)).RootElement;

        Assert.True(reply.GetProperty("ok").GetBoolean());
        var list = await host.Http.GetFromJsonAsync<JsonElement[]>("/api/favorites", Ct);
        var added = Assert.Single(list!, f => f.GetProperty("paths").EnumerateArray().Any(p => p.GetString() == show));
        await host.Http.DeleteAsync($"/api/favorites/{added.GetProperty("id").GetString()}", Ct);
    }
}
