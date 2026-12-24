using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Server.Tests;

/// <summary>Con clave, el servidor solo contesta a quien la trae.</summary>
public sealed class AccessKeyTests : IAsyncLifetime
{
    private const string _key = "la-de-esta-vez";

    private readonly TempDir _data = new("data");
    private readonly HttpClient _http = new();
    private WebApplication _app = null!;

    public async ValueTask InitializeAsync()
    {
        _app = ServerApp.Build(new ServerOptions(Port: 0, _data.Path, new FakeDevices().Source, ToolsFolder: _data.Path, Key: _key));
        await _app.StartAsync(TestContext.Current.CancellationToken);
        _http.BaseAddress = new Uri(_app.Urls.Single() + "/v1/");
    }

    [Theory]
    [InlineData(null, 401)]
    [InlineData("otra", 401)]
    [InlineData(_key, 200)]
    public async Task Only_who_brings_the_key_is_answered(string? key, int status)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "copy/targets");
        if (key is not null)
        {
            request.Headers.Add("X-Api-Key", key);
        }

        using var response = await _http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(status, (int)response.StatusCode);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
        Assert.Equal(status == 200 ? null : "KeyRequired", (string?)body["error"]?["code"]);
    }

    [Theory]
    [InlineData("copy/live", HttpStatusCode.Unauthorized)]
    [InlineData("copy/live?key=otra", HttpStatusCode.Unauthorized)]
    [InlineData("copy/live?key=" + _key, HttpStatusCode.OK)]
    public async Task The_live_channel_takes_it_in_its_address(string path, HttpStatusCode status)
    {
        using var response = await _http.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, TestContext.Current.CancellationToken);

        Assert.Equal(status, response.StatusCode);
    }

    /// <summary>Antes de mandar la cabecera, el navegador pregunta si puede: esa pregunta va sin clave.</summary>
    [Fact]
    public async Task The_window_may_ask_whether_it_can_send_it()
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, "copy/targets")
        {
            Headers = { { "Origin", "tauri://localhost" }, { "Access-Control-Request-Method", "GET" }, { "Access-Control-Request-Headers", "x-api-key" } },
        };

        using var response = await _http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("tauri://localhost", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
        _data.Dispose();
    }
}
