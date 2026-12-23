using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Xpress.Engine.Copy.Next.Tests;

namespace Xpress.Engine.Server.Next.Tests;

/// <summary>La página para los clientes: se enciende, enseña cómo va sin decir rutas, y por su puerto no se llega a nada más.</summary>
public sealed class ClientPageTests : IDisposable
{
    private readonly TempDir _src = new("src");
    private readonly TempDir _dst = new("cliente");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task It_shows_each_device_without_paths()
    {
        await using var server = await TestServer.StartAsync();
        Assert.False((bool)(await server.GetAsync("copy/client-page")).Body!["running"]!);
        var copy = await server.PostAsync("copy/copies", new { paths = new[] { _src.File("secreto.bin", 5) }, targets = new[] { await server.AddTargetAsync(_dst.Path) } });
        await server.FinishedAsync((long)copy.Body!["id"]!);

        using var client = await TurnOnAsync(server);
        var text = await client.GetStringAsync("state", Cancel);
        var target = JsonNode.Parse(text)!["targets"]![0]!;
        Assert.Equal(("done", 100, 1, 5), ((string)target["state"]!, (int)target["percent"]!, (int)target["filesDone"]!, (int)target["bytesDone"]!));
        Assert.DoesNotContain(Path.GetDirectoryName(_dst.Path)!, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secreto", text, StringComparison.OrdinalIgnoreCase);

        var page = await client.GetAsync("", Cancel);
        Assert.Equal(("text/html", "no-store"), (page.Content.Headers.ContentType?.MediaType, page.Headers.CacheControl?.ToString()));
        Assert.Contains("<table", await page.Content.ReadAsStringAsync(Cancel), StringComparison.Ordinal);
    }

    [Fact]
    public async Task By_its_port_nothing_else_answers_and_off_nobody_listens()
    {
        await using var server = await TestServer.StartAsync();
        using var client = await TurnOnAsync(server);
        foreach (var path in new[] { "v1/copy/snapshot", "v1/copy/client-page", "v1/openapi.json", "v1/copy/targets" }) Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path, Cancel)).StatusCode);
        foreach (var path in new[] { "", "state", "v1/copy/pause" }) Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(path, new { }, Cancel)).StatusCode);

        var off = (await server.PatchAsync("copy/client-page", new { enabled = false, showFiles = false })).Body!;
        Assert.Equal((false, false, false), ((bool)off["enabled"]!, (bool)off["running"]!, (bool)off["showFiles"]!));
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("state", Cancel));
        Assert.Equal(400, (await server.PostAsync("copy/client-page/open", new { address = "1.2.3.4" })).Status);
    }

    private static async Task<HttpClient> TurnOnAsync(TestServer server)
    {
        var page = (await server.PatchAsync("copy/client-page", new { enabled = true })).Body!;
        Assert.True((bool)page["running"]!);
        return new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{page["port"]}/") };
    }

    public void Dispose()
    {
        _src.Dispose();
        _dst.Dispose();
    }
}
