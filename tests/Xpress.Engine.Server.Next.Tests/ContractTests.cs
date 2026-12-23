using System.Text.Json;
using System.Text.Json.Nodes;

namespace Xpress.Engine.Server.Next.Tests;

/// <summary>El contrato está escrito en <c>openapi.json</c>: si cambia, se nota.</summary>
public sealed class ContractTests
{
    [Fact]
    public async Task The_contract_is_the_written_one()
    {
        await using var server = await TestServer.StartAsync();
        var document = (await server.GetAsync("openapi.json")).Body!.AsObject();
        document.Remove("servers");   // el puerto cambia
        var now = document.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";
        var path = Path.Combine(Sources.Root, "openapi.json");
        var written = File.Exists(path) ? await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken) : "";
        if (written.ReplaceLineEndings("\n") == now.ReplaceLineEndings("\n")) return;
        await File.WriteAllTextAsync(path, now, TestContext.Current.CancellationToken);
        Assert.Fail("El contrato cambió: openapi.json se acaba de reescribir. Repasa el diff y vuelve a pasar la prueba.");
    }

    [Fact]
    public async Task Every_route_has_a_name_and_says_what_it_does()
    {
        await using var server = await TestServer.StartAsync();
        var routes = (await server.GetAsync("openapi.json")).Body!["paths"]!.AsObject()
            .SelectMany(p => p.Value!.AsObject().Select(o => (Route: $"{o.Key} {p.Key}", Operation: (JsonObject)o.Value!))).ToList();
        Assert.NotEmpty(routes);
        Assert.Empty(routes.Where(r => r.Operation["operationId"] is null || r.Operation["summary"] is null).Select(r => r.Route));
    }
}
