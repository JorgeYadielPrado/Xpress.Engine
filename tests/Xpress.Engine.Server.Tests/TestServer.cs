using System.Net;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Xpress.Engine.Copy;
using Xpress.Engine.Copy.Tests;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;

namespace Xpress.Engine.Server.Tests;

/// <summary>El servidor de verdad en un puerto libre, hablado como lo haría la app: solo HTTP y JSON.</summary>
internal sealed class TestServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly HttpClient _http;

    private readonly TempDir? _data;

    private TestServer(WebApplication app, TempDir? data) =>
        (_app, _http, _data) = (app, new HttpClient { BaseAddress = new Uri(app.Urls.Single() + "/v1/") }, data);

    /// <summary>Donde contesta, con «/v1».</summary>
    public Uri Address => new(_http.BaseAddress!.AbsoluteUri.TrimEnd('/'));

    /// <summary>Su motor, para preparar lo que la API no deja pedir.</summary>
    public CopyEngine Engine => _app.Services.GetRequiredService<CopyEngine>();

    /// <summary>Los nombres de los dispositivos, para ponerlos a mitad de lo que no se puede parar desde la API.</summary>
    public DeviceAliases Aliases => _app.Services.GetRequiredService<DeviceAliases>();

    public SeenDevices Devices => _app.Services.GetRequiredService<SeenDevices>();

    /// <param name="before">Lo que se le añade antes de arrancar.</param>
    /// <param name="data">Su carpeta de datos, para arrancar otro con lo que dejó este. Sin ella, una suya.</param>
    /// <param name="devices">Los que hay conectados. Sin ellos, ninguno: nunca los del equipo.</param>
    /// <param name="tools">Dónde está FFmpeg. Sin ella, no hay: tampoco el del equipo.</param>
    public static async Task<TestServer> StartAsync(Action<WebApplication>? before = null, string? data = null, DeviceSource? devices = null, string? pipe = null, string? tools = null)
    {
        var own = data is null ? new TempDir("data") : null;
        var app = ServerApp.Build(new ServerOptions(Port: 0, data ?? own!.Path, devices ?? new FakeDevices().Source, pipe, ToolsFolder: tools ?? (data ?? own!.Path)));
        before?.Invoke(app);
        await app.StartAsync(TestContext.Current.CancellationToken);
        var server = new TestServer(app, own);
        // Las carpetas de prueba reciben lo tirado tal cual; de serie, un disco conserva la ruta entera.
        await server.PatchAsync("copy/settings", new { structure = new { disks = "noStructure" } });
        return server;
    }

    /// <summary>Si una página de ahí puede leer lo que contesta.</summary>
    public async Task<bool> AllowsAsync(string origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "copy/targets") { Headers = { { "Origin", origin } } };
        using var response = await _http.SendAsync(request, TestContext.Current.CancellationToken);
        return response.Headers.Contains("Access-Control-Allow-Origin");
    }

    /// <summary>Una orden sin datos, como la que podría mandar una página web. Devuelve su estado y su código de error.</summary>
    /// <param name="host">El nombre con el que llama a este equipo; sin él, el de siempre.</param>
    public async Task<(int Status, string? Code)> OrderFromAsync(string? origin, string? host = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "copy/targets/99/pause");
        request.Headers.Host = host;
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        using var response = await _http.SendAsync(request, TestContext.Current.CancellationToken);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
        return ((int)response.StatusCode, (string?)body["error"]?["code"]);
    }

    /// <summary>El contrato, tal cual: es un documento, no una respuesta de la API.</summary>
    public async Task<JsonObject> ContractAsync() =>
        JsonNode.Parse(await _http.GetStringAsync("openapi.json", TestContext.Current.CancellationToken))!.AsObject();

    public Task<(int Status, JsonNode? Body)> GetAsync(string path) => SendAsync(HttpMethod.Get, path, null);

    public Task<(int Status, JsonNode? Body)> PostAsync(string path, object? body = null) =>
        SendAsync(HttpMethod.Post, path, body is null ? null : JsonContent.Create(body));

    public Task<(int Status, JsonNode? Body)> PostTextAsync(string path, string text, string type) =>
        SendAsync(HttpMethod.Post, path, new StringContent(text, Encoding.UTF8, type));

    public Task<(int Status, JsonNode? Body)> PatchAsync(string path, object body) => SendAsync(HttpMethod.Patch, path, JsonContent.Create(body));

    public Task<(int Status, JsonNode? Body)> PutAsync(string path, object body) => SendAsync(HttpMethod.Put, path, JsonContent.Create(body));

    public Task<(int Status, JsonNode? Body)> DeleteAsync(string path) => SendAsync(HttpMethod.Delete, path, null);

    public async Task<int> AddTargetAsync(string path) => (int)(await PostAsync("copy/targets", new { path })).Body!["id"]!;

    /// <summary>El canal en vivo: cada aviso, según llega.</summary>
    public async IAsyncEnumerable<JsonNode> WatchAsync([EnumeratorCancellation] CancellationToken cancel = default, string channel = "copy/live")
    {
        await using var stream = await _http.GetStreamAsync(channel, cancel);
        await foreach (var item in SseParser.Create(stream).EnumerateAsync(cancel))
        {
            yield return JsonNode.Parse(item.Data)!;
        }
    }

    /// <summary>Espera a que una copia acabe y devuelve lo último que se dijo de ella.</summary>
    public async Task<JsonNode> FinishedAsync(long copy)
    {
        for (var limit = DateTime.UtcNow.AddSeconds(30); DateTime.UtcNow < limit; await Task.Delay(20))
        {
            if ((await GetAsync($"copy/copies/{copy}")).Body is { } now && now["result"] is not null)
            {
                return now;
            }
        }

        throw new TimeoutException();
    }

    /// <summary>Espera a que una operación acabe y devuelve lo último que se dijo de ella.</summary>
    public async Task<JsonNode> EndedAsync((int Status, JsonNode? Body) started)
    {
        Assert.Equal(200, started.Status);
        for (var limit = DateTime.UtcNow.AddSeconds(20); DateTime.UtcNow < limit; await Task.Delay(20, TestContext.Current.CancellationToken))
        {
            if ((await GetAsync($"copy/operations/{started.Body!["operation"]}")).Body is { } now && now["result"] is not null)
            {
                return now;
            }
        }

        throw new TimeoutException();
    }

    /// <summary>Pide y comprueba que lo que llega es un resultado. Devuelve lo de dentro: los datos o el error.</summary>
    private async Task<(int, JsonNode?)> SendAsync(HttpMethod method, string path, HttpContent? content)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        using var response = await _http.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var result = JsonNode.Parse(text)!.AsObject();
        var ok = (bool)result["ok"]!;
        Assert.Equal(ok, response.StatusCode == HttpStatusCode.OK);
        Assert.Equal(ok, result["error"] is null);
        Assert.Empty(result.Select(p => p.Key).Except(ok ? ["ok", "data"] : ["ok", "error"]));
        return ((int)response.StatusCode, ok ? result["data"] : result["error"]);
    }

    /// <summary>Cierra el servidor como al salir de la app, con quien esté conectado.</summary>
    public Task StopAsync() => _app.StopAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
        _data?.Dispose();
    }
}
