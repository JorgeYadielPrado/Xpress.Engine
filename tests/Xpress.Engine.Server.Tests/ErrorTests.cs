using Microsoft.AspNetCore.Builder;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Server.Tests;

/// <summary>Todo error sale igual: un código fijo y su texto en español.</summary>
public sealed class ErrorTests
{
    [Fact]
    public async Task Each_problem_has_its_status_its_code_and_its_text()
    {
        using var dst = new TempDir("dst");
        await using var server = await TestServer.StartAsync();
        var target = await server.AddTargetAsync(dst.Path);
        int[] here = [target];
        string[] paths = [dst.Path];

        await FailsAsync(404, "CopyNotFound", "No existe esa copia.", server.GetAsync("copy/copies/99"));
        await FailsAsync(404, "TargetNotFound", "No existe ese destino.", server.PostAsync("copy/targets/99/pause"));
        await FailsAsync(404, "TargetNotFound", null, server.PostAsync("copy/copies", new { paths, targets = new[] { target, 99 } }));
        await FailsAsync(400, "NothingToCopy", null, server.PostAsync("copy/copies", new { paths = Array.Empty<string>(), targets = here }));
        await FailsAsync(400, "NoTargets", null, server.PostAsync("copy/copies", new { paths, targets = Array.Empty<int>() }));
        await FailsAsync(400, "InvalidFolderName", null, server.PostAsync("copy/copies", new { paths, targets = here, into = "../fuera" }));
        await FailsAsync(400, "InvalidRequest", "La petición no es válida.", server.PostAsync("copy/copies", new { targets = here }));
        await FailsAsync(400, "InvalidRequest", null, server.PostAsync("copy/copies", new { paths, targets = here, mode = "nada" }));
        await FailsAsync(400, "InvalidRequest", null, server.PostAsync("copy/copies", new { paths, targets = here, mode = 1 }));
        await FailsAsync(400, "InvalidRequest", null, server.PostAsync("copy/copies"));
        await FailsAsync(400, "InvalidRequest", null, server.PostTextAsync("copy/copies", "{ roto", "application/json"));
        await FailsAsync(400, "InvalidRequest", null, server.PostTextAsync("copy/copies", "hola", "text/plain"));
        await FailsAsync(404, "RouteNotFound", "Esa ruta no existe.", server.GetAsync("nada"));
        await FailsAsync(405, "MethodNotAllowed", "Esa ruta no se pide así.", server.DeleteAsync("copy/targets"));
        await FailsAsync(503, "TargetMissing", null, server.PostAsync("copy/targets", new { path = Path.Combine(dst.Path, "falta") }));
    }

    [Theory]
    [InlineData("""{ "mode": "copy" }""", "paths: Falta. targets: Falta.")]
    [InlineData("""{ "paths": ["a"] }""", "targets: Falta.")]
    [InlineData("""{ "paths": null, "targets": [1] }""", "paths: No es válido.")]
    [InlineData("""{ "paths": ["a"], "targets": ["uno"] }""", "targets[0]: No es válido.")]
    [InlineData("""{ "paths": ["a"], "targets": [1], "mode": "nada" }""", "mode: No es válido.")]
    [InlineData("""{ roto""", null)]
    [InlineData("", null)]
    public async Task A_bad_request_says_which_field_is_wrong(string body, string? fields)
    {
        await using var server = await TestServer.StartAsync();
        var (status, error) = await server.PostTextAsync("copy/copies", body, "application/json");
        Assert.Equal((400, "InvalidRequest"), (status, (string)error!["code"]!));
        Assert.Equal(fields, error["fields"] is { } wrong ? string.Join(' ', wrong.AsObject().Select(f => $"{f.Key}: {f.Value}")) : null);
    }

    [Theory]
    [InlineData(null, null, true)]   // un programa
    [InlineData("tauri://localhost", null, true)]
    [InlineData("http://tauri.localhost", null, true)]
    [InlineData("http://localhost:5173", null, true)]
    [InlineData("https://example.com", null, false)]
    [InlineData("https://localhost.example.com", null, false)]
    [InlineData("null", null, false)]   // una página encerrada en otra
    [InlineData(null, "example.com", false)]   // un nombre de fuera que apunta aquí
    public async Task A_web_page_from_outside_cannot_give_orders(string? origin, string? host, bool heard)
    {
        await using var server = await TestServer.StartAsync();
        Assert.Equal(heard ? (404, "TargetNotFound") : (403, "NotFromHere"), await server.OrderFromAsync(origin, host));
    }

    [Fact]
    public async Task What_nobody_expected_says_nothing_of_the_inside_and_the_server_goes_on()
    {
        await using var server = await TestServer.StartAsync(app => app.MapGet("/v1/broken", string () => throw new InvalidOperationException("secreto")));
        await FailsAsync(500, "Unexpected", null, server.GetAsync("broken"));
        Assert.DoesNotContain("secreto", (await server.GetAsync("broken")).Body!.ToJsonString());
        Assert.Equal(200, (await server.GetAsync("copy/targets")).Status);
    }

    private static async Task FailsAsync(int status, string code, string? text, Task<(int Status, System.Text.Json.Nodes.JsonNode? Body)> answer)
    {
        var (was, body) = await answer;
        Assert.Equal((status, code), (was, (string?)body?["code"]));
        if (text is not null)
        {
            Assert.Equal(text, (string)body!["message"]!);
        }
        else
        {
            Assert.NotEmpty((string)body!["message"]!);
        }
    }
}
