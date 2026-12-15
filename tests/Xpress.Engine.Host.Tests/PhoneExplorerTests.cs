using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xpress.Engine.Copy;
using Xpress.Engine.Host.Services;

namespace Xpress.Engine.Host.Tests;

/// <summary>
/// El explorador de un celular por la API: abrirlo para la copia entre ficheros en todos los
/// almacenamientos del teléfono y cerrarlo la reanuda; lo que el teléfono no puede hacer aún queda
/// pendiente y se ve; «ocupado» es un 409 con el fichero en curso.
/// </summary>
[Collection("host")]
public sealed class PhoneExplorerTests(HostFixture host) : IClassFixture<HostFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Un almacenamiento de un teléfono de mentira: raíz <c>mtp://</c>, sin <c>FileSystem</c>, con su
    /// explorador sobre una carpeta de verdad. Escribe despacio, y se le puede frenar lo que edita
    /// (como un teléfono terminando un fichero) o hacer que esté «ocupado» al mirar.
    /// </summary>
    private sealed class FakePhone(string folder, string serial, string storage) : ITargetDriver, ITargetBrowser
    {
        private readonly FileSystemTargetDriver _disk = new(folder);
        public string Root { get; } = $"mtp://{serial}/{storage}/";
        public TargetDriverCapabilities Capabilities { get; } = new()
        {
            WritesInChunks = true, WritesAtOffset = false, Renames = true, SetsDate = false, Unbuffered = false, FileSystem = false,
        };
        public ManualResetEventSlim Edits { get; } = new(true);
        public string? BusyWith { get; set; }
        /// <summary>Lo que lanza el próximo crear carpeta (un error que no es de E/S, como los de WPD).</summary>
        public Exception? CreateFails { get; set; }
        public TimeSpan WriteDelay { get; set; }

        public bool RootExists() => _disk.RootExists();
        public bool Responds() => _disk.Responds();
        public long? FreeSpace() => _disk.FreeSpace();
        public IReadOnlyList<TargetFileStat?> Stat(IReadOnlyList<string> paths) => _disk.Stat(paths);
        public ITargetPart OpenPart(TargetPartRequest request, Action<string>? abandoned = null) =>
            new SlowPart(_disk.OpenPart(request with { WriteMode = WriteMode.Buffered }, abandoned), this);
        public bool DeletePart(string path) => _disk.DeletePart(path);
        public Guid? ReadMarker() => _disk.ReadMarker();
        public void WriteMarker(Guid sessionId) => _disk.WriteMarker(sessionId);
        public void DeleteMarker() => _disk.DeleteMarker();

        public TargetListing Browse(string folder) => BusyWith is { } file
            ? throw EngineErrors.Reason(ReasonCode.TargetBusy, Root, file)
            : new TargetListing(List(folder));
        public IReadOnlyList<TargetEntry>? List(string folder, bool recursive = false, bool hidden = false) => _disk.List(folder, recursive, hidden);
        public TargetEntry? Entry(string path) => _disk.Entry(path);
        public (long Free, long Total)? Space() => _disk.Space();
        public void CreateFolder(string path)
        {
            Edits.Wait();
            if (CreateFails is { } e) { CreateFails = null; throw e; }
            _disk.CreateFolder(path);
        }
        public void Move(string from, string to) { Edits.Wait(); _disk.Move(from, to); }
        public void Delete(string path) { Edits.Wait(); _disk.Delete(path); }

        private sealed class SlowPart(ITargetPart inner, FakePhone phone) : ITargetPart
        {
            public string Path => inner.Path;
            public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, long offset, CancellationToken cancellationToken)
            {
                if (phone.WriteDelay > TimeSpan.Zero) await Task.Delay(phone.WriteDelay, cancellationToken);
                await inner.WriteAsync(data, offset, cancellationToken);
            }
            public ValueTask CompleteAsync(CancellationToken cancellationToken) => inner.CompleteAsync(cancellationToken);
            public ValueTask<bool> AbortAsync() => inner.AbortAsync();
        }
    }

    private (FakePhone Phone, Target Target) AddPhone(string serial, string storage)
    {
        var folder = Path.Combine(host.DataDir, $"tel-{serial}-{storage}");
        Directory.CreateDirectory(folder);
        var phone = new FakePhone(folder, serial, storage);
        var engine = host.Services.GetRequiredService<CopyEngine>();
        return (phone, engine.AddTarget(phone, new TargetConfig { Read = Read.Isolated(chunk: 64 * 1024, maxRam: 256 * 1024) }));
    }

    private string MakeShow(string name, int files, int size)
    {
        var show = Path.Combine(host.DataDir, name, "Show");
        Directory.CreateDirectory(show);
        for (var i = 0; i < files; i++) File.WriteAllBytes(Path.Combine(show, $"e{i}.bin"), new byte[size]);
        return show;
    }

    private async Task<JsonElement> TargetView(int id)
    {
        var snapshot = await host.Http.GetFromJsonAsync<JsonElement>("/api/snapshot", Ct);
        return snapshot.GetProperty("targets").EnumerateArray().Single(t => t.GetProperty("id").GetInt32() == id);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!await condition())
        {
            if (DateTime.UtcNow > limit) throw new TimeoutException($"No se cumplió: {what}");
            await Task.Delay(30, Ct);
        }
    }

    [Fact]
    public async Task Exploring_a_phone_pauses_its_storages_between_files_and_closing_resumes_only_those()
    {
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var (phone, inner) = AddPhone("SERIE1", "int");
        var (_, sd) = AddPhone("SERIE1", "sd");
        var (_, other) = AddPhone("OTRO", "int");
        phone.WriteDelay = TimeSpan.FromMilliseconds(15);
        sd.Pause();   // pausado a mano antes: se queda así al cerrar
        var job = engine.Copy([MakeShow("origen-explorar", 4, 400_000)], [inner]);
        await WaitUntilAsync(async () => (await TargetView(inner.Id)).TryGetProperty("current", out var c) && c.ValueKind == JsonValueKind.Object, "copiando");

        var open = await (await host.Http.PostAsync($"/api/targets/{inner.Id}/explore", null, Ct)).EnsureSuccessStatusCode()
            .Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(open.GetProperty("pausesCopy").GetBoolean());
        Assert.True(inner.IsPaused);
        Assert.False(other.IsPaused);   // otro teléfono: nada que ver
        var view = await TargetView(inner.Id);
        Assert.True(view.GetProperty("exploring").GetBoolean());
        Assert.Equal("paused", view.GetProperty("state").GetString());

        // Termina el fichero que tenía y no empieza otro.
        await WaitUntilAsync(async () => (await TargetView(inner.Id)) is var v && !v.GetProperty("isPausing").GetBoolean()
            && (!v.TryGetProperty("current", out var c) || c.ValueKind == JsonValueKind.Null), "pausado entre ficheros");
        var done = (await TargetView(inner.Id)).GetProperty("filesDone").GetInt32();
        Assert.InRange(done, 1, 3);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(host.DataDir, "tel-SERIE1-int"), "*.xpart", SearchOption.AllDirectories));

        phone.WriteDelay = TimeSpan.Zero;
        (await host.Http.DeleteAsync($"/api/targets/{inner.Id}/explore", Ct)).EnsureSuccessStatusCode();
        Assert.False(inner.IsPaused);
        Assert.True(sd.IsPaused);
        Assert.False((await TargetView(inner.Id)).GetProperty("exploring").GetBoolean());
        Assert.Equal(4, (await job.Completion.WaitAsync(TimeSpan.FromSeconds(30), Ct)).Completed);
        sd.Resume();
    }

    [Fact]
    public async Task With_the_virtual_explorer_exploring_never_pauses_the_copy()
    {
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var (_, inner) = AddPhone("SERIE5", "int");
        var (_, sd) = AddPhone("SERIE5", "sd");
        inner.Explorer.SetVirtual(true);

        // Abierto en virtual: ni este almacenamiento ni el otro se paran, y lo que se manda copiar termina.
        var open = await (await host.Http.PostAsync($"/api/targets/{inner.Id}/explore", null, Ct)).EnsureSuccessStatusCode()
            .Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.False(open.GetProperty("pausesCopy").GetBoolean());
        Assert.False(inner.IsPaused);
        Assert.False(sd.IsPaused);
        var job = engine.Copy([MakeShow("origen-virtual", 3, 100_000)], [inner]);
        Assert.Equal(3, (await job.Completion.WaitAsync(TimeSpan.FromSeconds(30), Ct)).Completed);
        Assert.False((await TargetView(inner.Id)).GetProperty("exploring").GetBoolean());
        (await host.Http.DeleteAsync($"/api/targets/{inner.Id}/explore", Ct)).EnsureSuccessStatusCode();

        // Abierto sin virtual (pausa) y pasado a virtual: el siguiente vistazo lo reanuda.
        inner.Explorer.SetVirtual(false);
        (await host.Http.PostAsync($"/api/targets/{inner.Id}/explore", null, Ct)).EnsureSuccessStatusCode();
        Assert.True(inner.IsPaused);
        inner.Explorer.SetVirtual(true);
        (await host.Http.GetAsync($"/api/targets/{inner.Id}/browse", Ct)).EnsureSuccessStatusCode();
        Assert.False(inner.IsPaused);
        Assert.False(sd.IsPaused);
        (await host.Http.DeleteAsync($"/api/targets/{inner.Id}/explore", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task An_explorer_that_stops_looking_expires_and_a_manual_pause_wins()
    {
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var (_, a) = AddPhone("SERIE2", "int");
        using var sessions = new ExplorerSessions(engine, TimeSpan.FromMilliseconds(200));

        Assert.True(sessions.Open(a));
        Assert.True(a.IsPaused);
        await WaitUntilAsync(() => Task.FromResult(!a.IsPaused), "caduca y sigue");

        // Pausado a mano mientras se explora: manda el usuario, no se reanuda al cerrar.
        sessions.Open(a);
        sessions.Forget(a.Id);
        a.Pause();
        sessions.Close(a);
        Assert.True(a.IsPaused);
        a.Resume();

        // Un disco no se pausa.
        var diskRoot = Path.Combine(host.DataDir, "disco-explorar");
        Directory.CreateDirectory(diskRoot);
        var disk = engine.AddTarget(diskRoot);
        Assert.False(sessions.Open(disk));
        Assert.False(disk.IsPaused);
    }

    [Fact]
    public async Task Edits_wait_their_turn_and_show_as_pending_and_busy_is_a_409()
    {
        var (phone, t) = AddPhone("SERIE3", "int");
        Directory.CreateDirectory(Path.Combine(host.DataDir, "tel-SERIE3-int", "Fotos"));
        File.WriteAllBytes(Path.Combine(host.DataDir, "tel-SERIE3-int", "Fotos", "a.jpg"), new byte[10]);

        phone.Edits.Reset();   // el teléfono está terminando un fichero
        var renamed = await (await host.Http.PostAsJsonAsync($"/api/targets/{t.Id}/rename", new { path = "Fotos/a.jpg", name = "b.jpg" }, Ct))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(renamed.GetProperty("pending").GetBoolean());
        var created = await (await host.Http.PostAsJsonAsync($"/api/targets/{t.Id}/folder", new { path = "Fotos", name = "Nueva" }, Ct))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(created.GetProperty("pending").GetBoolean());

        var listing = await host.Http.GetFromJsonAsync<JsonElement>($"/api/targets/{t.Id}/browse?path=Fotos", Ct);
        var entries = listing.GetProperty("entries").EnumerateArray().ToList();
        var a = entries.Single(e => e.GetProperty("name").GetString() == "a.jpg");
        Assert.Equal("rename", a.GetProperty("edit").GetString());
        Assert.Equal("b.jpg", a.GetProperty("newName").GetString());
        var nueva = entries.Single(e => e.GetProperty("name").GetString() == "Nueva");
        Assert.Equal("create", nueva.GetProperty("edit").GetString());

        phone.Edits.Set();   // queda libre: se hacen en orden
        await WaitUntilAsync(async () =>
        {
            var now = await host.Http.GetFromJsonAsync<JsonElement>($"/api/targets/{t.Id}/browse?path=Fotos", Ct);
            var names = now.GetProperty("entries").EnumerateArray().ToDictionary(e => e.GetProperty("name").GetString()!, e => e);
            return names.ContainsKey("b.jpg") && names.TryGetValue("Nueva", out var n) && (!n.TryGetProperty("edit", out var edit) || edit.ValueKind == JsonValueKind.Null);
        }, "renombrado y creada");

        // Ocupado y sin nada visto: 409 con el fichero en curso.
        phone.BusyWith = "video.mp4";
        var busy = await host.Http.GetAsync($"/api/targets/{t.Id}/browse?path=Otra", Ct);
        Assert.Equal(HttpStatusCode.Conflict, busy.StatusCode);
        var body = await busy.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(body.GetProperty("busy").GetBoolean());
        Assert.Contains("video.mp4", body.GetProperty("error").GetString());
        phone.BusyWith = null;

        // Sus ficheros no se abren desde aquí.
        var launch = await host.Http.PostAsJsonAsync($"/api/targets/{t.Id}/launch", new { path = "Fotos/b.jpg" }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, launch.StatusCode);
    }

    [Fact]
    public async Task Creating_or_renaming_in_the_queue_never_shows_as_deleting()
    {
        // Crear y renombrar van por la cola de borrados del teléfono, pero no son borrados: la foto no
        // dice «borrando» mientras esperan ni mientras se hacen.
        var (phone, t) = AddPhone("SERIE9", "int");
        Directory.CreateDirectory(Path.Combine(host.DataDir, "tel-SERIE9-int", "Fotos"));
        File.WriteAllBytes(Path.Combine(host.DataDir, "tel-SERIE9-int", "Fotos", "a.jpg"), new byte[10]);
        var deletes = host.Services.GetRequiredService<DeleteService>();

        phone.Edits.Reset();   // el teléfono está terminando un fichero: lo primero queda en curso y lo demás en cola
        var created = await (await host.Http.PostAsJsonAsync($"/api/targets/{t.Id}/folder", new { path = "", name = "Nueva" }, Ct))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(created.GetProperty("pending").GetBoolean());
        var renamed = await (await host.Http.PostAsJsonAsync($"/api/targets/{t.Id}/rename", new { path = "Fotos/a.jpg", name = "b.jpg" }, Ct))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(renamed.GetProperty("pending").GetBoolean());

        Assert.Null(deletes.StatusOf(t.Id));
        var snapshot = await host.Http.GetFromJsonAsync<JsonElement>("/api/snapshot", Ct);
        var view = snapshot.GetProperty("targets").EnumerateArray().Single(x => x.GetProperty("id").GetInt32() == t.Id);
        Assert.True(!view.TryGetProperty("deleting", out var deleting) || deleting.ValueKind == JsonValueKind.Null);

        phone.Edits.Set();
        await WaitUntilAsync(() => Task.FromResult(
            Directory.Exists(Path.Combine(host.DataDir, "tel-SERIE9-int", "Nueva"))
            && File.Exists(Path.Combine(host.DataDir, "tel-SERIE9-int", "Fotos", "b.jpg"))), "creada y renombrado");
        Assert.Null(deletes.StatusOf(t.Id));
    }

    [Fact]
    public async Task A_create_that_fails_with_any_error_is_reported_and_the_queue_keeps_working()
    {
        var (phone, t) = AddPhone("SERIE4", "int");
        var feed = host.Services.GetRequiredService<EventFeed>();
        var before = feed.Since(0).LastOrDefault()?.Seq ?? 0;

        // Espera su turno y falla con un error que no es de E/S: se avisa, no se pierde.
        phone.Edits.Reset();
        phone.CreateFails = new System.Runtime.InteropServices.COMException("WPD: el teléfono dijo que no");
        var created = await (await host.Http.PostAsJsonAsync($"/api/targets/{t.Id}/folder", new { path = "", name = "Nueva" }, Ct))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(created.GetProperty("pending").GetBoolean());
        phone.Edits.Set();
        await WaitUntilAsync(() => Task.FromResult(feed.Since(before).Any(n => n.Text.Contains("el teléfono dijo que no"))), "el aviso del fallo");

        // Sin esperar turno, el error va en la respuesta.
        phone.CreateFails = new InvalidCastException("raro");
        var direct = await host.Http.PostAsJsonAsync($"/api/targets/{t.Id}/folder", new { path = "", name = "Nueva" }, Ct);
        Assert.False(direct.IsSuccessStatusCode);
        Assert.Contains("raro", await direct.Content.ReadAsStringAsync(Ct));

        // La cola sigue viva: el siguiente se hace.
        var ok = await (await host.Http.PostAsJsonAsync($"/api/targets/{t.Id}/folder", new { path = "", name = "Nueva" }, Ct))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("Nueva", ok.GetProperty("path").GetString());
        Assert.True(Directory.Exists(Path.Combine(host.DataDir, "tel-SERIE4-int", "Nueva")));
    }

    [Fact]
    public async Task A_new_folder_waiting_its_turn_comes_back_with_its_path_and_is_created_with_the_name_typed()
    {
        var (phone, t) = AddPhone("SERIE6", "int");
        var dir = Path.Combine(host.DataDir, "tel-SERIE6-int");
        async Task<JsonElement> Post(string url, object body) =>
            (await (await host.Http.PostAsJsonAsync(url, body, Ct)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Ct));

        // El teléfono está con otra cosa (la primera carpeta, que ya empezó): la segunda espera detrás.
        phone.Edits.Reset();
        var first = await Post($"/api/targets/{t.Id}/folder", new { path = "", name = "Primera" });
        Assert.True(first.GetProperty("pending").GetBoolean());
        var created = await Post($"/api/targets/{t.Id}/folder", new { path = "", name = "Nueva carpeta" });
        Assert.True(created.GetProperty("pending").GetBoolean());
        Assert.Equal("Nueva carpeta", created.GetProperty("path").GetString());   // la interfaz pide el nombre aquí

        // Se escribe su nombre mientras espera: se crea ya con ese, sin pasar por «Nueva carpeta».
        var renamed = await Post($"/api/targets/{t.Id}/rename", new { path = "Nueva carpeta", name = "Viaje" });
        Assert.Equal("Viaje", renamed.GetProperty("path").GetString());
        var listing = await host.Http.GetFromJsonAsync<JsonElement>($"/api/targets/{t.Id}/browse", Ct);
        Assert.Contains(listing.GetProperty("entries").EnumerateArray(), e => e.GetProperty("name").GetString() == "Viaje");

        phone.Edits.Set();
        await WaitUntilAsync(() => Task.FromResult(Directory.Exists(Path.Combine(dir, "Viaje")) && Directory.Exists(Path.Combine(dir, "Primera"))), "las dos carpetas");
        Assert.False(Directory.Exists(Path.Combine(dir, "Nueva carpeta")));
    }

    [Fact]
    public async Task A_device_that_cannot_be_explored_is_a_400_not_a_500()
    {
        var engine = host.Services.GetRequiredService<CopyEngine>();
        var folder = Path.Combine(host.DataDir, "sin-explorador");
        Directory.CreateDirectory(folder);
        var target = engine.AddTarget(new NoBrowser(folder));
        var response = await host.Http.GetAsync($"/api/targets/{target.Id}/browse", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var delete = await host.Http.PostAsJsonAsync($"/api/targets/{target.Id}/delete", new { paths = new[] { "x" } }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
    }

    private sealed class NoBrowser(string folder) : ITargetDriver
    {
        private readonly FileSystemTargetDriver _disk = new(folder);
        public string Root { get; } = "mtp://SINEXP/int/";
        public TargetDriverCapabilities Capabilities { get; } = new()
        {
            WritesInChunks = true, WritesAtOffset = false, Renames = true, SetsDate = false, Unbuffered = false, FileSystem = false,
        };
        public bool RootExists() => _disk.RootExists();
        public bool Responds() => _disk.Responds();
        public long? FreeSpace() => _disk.FreeSpace();
        public IReadOnlyList<TargetFileStat?> Stat(IReadOnlyList<string> paths) => _disk.Stat(paths);
        public ITargetPart OpenPart(TargetPartRequest request, Action<string>? abandoned = null) => _disk.OpenPart(request, abandoned);
        public bool DeletePart(string path) => _disk.DeletePart(path);
        public Guid? ReadMarker() => _disk.ReadMarker();
        public void WriteMarker(Guid sessionId) => _disk.WriteMarker(sessionId);
        public void DeleteMarker() => _disk.DeleteMarker();
    }
}
