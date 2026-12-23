using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Server.Next.Tests;

/// <summary>El servidor de verdad en un puerto libre, hablado como lo haría la app: solo HTTP y JSON.</summary>
internal sealed class TestServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly HttpClient _http;

    private TestServer(WebApplication app) => (_app, _http) = (app, new HttpClient { BaseAddress = new Uri(app.Urls.Single() + "/v1/") });

    public static async Task<TestServer> StartAsync()
    {
        var app = ServerApp.Build(CopyEngine.Create(new EngineOptions { Culture = CultureInfo.GetCultureInfo("es") }), port: 0);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return new TestServer(app);
    }

    public Task<(int Status, JsonNode? Body)> GetAsync(string path) => SendAsync(HttpMethod.Get, path, null);

    public Task<(int Status, JsonNode? Body)> PostAsync(string path, object? body = null) => SendAsync(HttpMethod.Post, path, body);

    public Task<(int Status, JsonNode? Body)> DeleteAsync(string path) => SendAsync(HttpMethod.Delete, path, null);

    public async Task<int> AddTargetAsync(string path) => (int)(await PostAsync("targets", new { path })).Body!["id"]!;

    /// <summary>Espera a que una copia acabe y devuelve lo último que se dijo de ella.</summary>
    public async Task<JsonNode> FinishedAsync(long copy)
    {
        for (var limit = DateTime.UtcNow.AddSeconds(30); DateTime.UtcNow < limit; await Task.Delay(20))
            if ((await GetAsync($"copies/{copy}")).Body is { } now && now["result"] is not null) return now;
        throw new TimeoutException();
    }

    private async Task<(int, JsonNode?)> SendAsync(HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await _http.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return ((int)response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text));
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
    }
}
