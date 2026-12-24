using System.Text.Json;
using System.Text.Json.Nodes;

namespace Xpress.Engine.Server.Tests;

/// <summary>El contrato está escrito en <c>openapi.json</c>: si cambia, se nota.</summary>
public sealed class ContractTests
{
    [Fact]
    public async Task The_contract_is_the_written_one()
    {
        await using var server = await TestServer.StartAsync();
        var document = await server.ContractAsync();
        document.Remove("servers");   // el puerto cambia
        var now = document.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";
        var path = Path.Combine(Sources.Root, "openapi.json");
        var written = File.Exists(path) ? await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken) : "";
        if (written.ReplaceLineEndings("\n") == now.ReplaceLineEndings("\n"))
        {
            return;
        }

        await File.WriteAllTextAsync(path, now, TestContext.Current.CancellationToken);
        Assert.Fail($"El contrato cambió: openapi.json se acaba de reescribir. Repasa el diff y vuelve a pasar la prueba. {FirstChange(written, now)}");
    }

    /// <summary>Dónde empieza a ser distinto: en la CI no se ve el fichero reescrito.</summary>
    private static string FirstChange(string written, string now)
    {
        var (before, after) = (written.ReplaceLineEndings("\n").Split('\n'), now.ReplaceLineEndings("\n").Split('\n'));
        var at = before.Zip(after).TakeWhile(l => l.First == l.Second).Count();
        return $"Línea {at + 1}. Escrito:\n{Around(before)}\nAhora:\n{Around(after)}";

        string Around(string[] lines) => string.Join('\n', lines.Skip(Math.Max(0, at - 6)).Take(14));
    }

    [Fact]
    public async Task Every_route_has_a_name_and_says_what_it_does()
    {
        await using var server = await TestServer.StartAsync();
        var routes = (await server.ContractAsync())["paths"]!.AsObject()
            .SelectMany(p => p.Value!.AsObject().Select(o => (Route: $"{o.Key} {p.Key}", Operation: (JsonObject)o.Value!))).ToList();
        Assert.NotEmpty(routes);
        Assert.Empty(routes.Where(r => r.Operation["operationId"] is null || r.Operation["summary"] is null).Select(r => r.Route));
    }
}
