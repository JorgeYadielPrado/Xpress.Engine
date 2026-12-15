using System.Text.Json;
using System.Text.Json.Nodes;

namespace Xpress.Engine.Host.Tests;

/// <summary>
/// El documento OpenAPI que se sirve en <c>/api/openapi.json</c> y su copia en
/// <c>docs/site/openapi.json</c> (de la que se generan clientes) son iguales. Si cambia un endpoint, el
/// test reescribe la copia y falla: se revisa el diff y se vuelve a pasar.
/// </summary>
[Collection("host")]
public sealed class OpenApiTests(HostFixture host) : IClassFixture<HostFixture>
{
    [Fact]
    public async Task The_written_openapi_document_is_up_to_date()
    {
        var served = await host.Http.GetStringAsync("/api/openapi.json", TestContext.Current.CancellationToken);
        // Las descripciones salen de los /// del código: en Windows el fuente tiene CRLF y llegan con
        // «\r\n» dentro de los textos. El documento escrito es el mismo en todos los sistemas.
        served = served.Replace(@"\r\n", @"\n", StringComparison.Ordinal);
        var pretty = JsonNode.Parse(served)!.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
        var file = Path.Combine(PublicApiTests.RepoRoot(), "docs", "site", "openapi.json");
        var written = File.Exists(file) ? await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken) : "";

        if (written.ReplaceLineEndings("\n") == pretty) return;
        await File.WriteAllTextAsync(file, pretty, TestContext.Current.CancellationToken);
        Assert.Fail("El documento OpenAPI cambió: se reescribió docs/site/openapi.json. Revisa el diff y vuelve a pasar el test.");
    }

    [Fact]
    public async Task Every_endpoint_is_in_the_document()
    {
        var served = JsonNode.Parse(await host.Http.GetStringAsync("/api/openapi.json", TestContext.Current.CancellationToken))!;
        var paths = served["paths"]!.AsObject().Select(p => p.Key).ToList();
        Assert.Contains("/api/snapshot", paths);
        Assert.Contains(paths, p => p.StartsWith("/api/targets", StringComparison.Ordinal));
        Assert.NotNull(served["components"]?["schemas"]?["HostError"]);
    }

    /// <summary>
    /// Toda respuesta con cuerpo dice su tipo: la interfaz genera sus tipos del documento, y un
    /// <c>object</c> o un tipo anónimo saldría como esquema vacío.
    /// </summary>
    [Fact]
    public async Task Every_response_body_has_a_schema()
    {
        var served = JsonNode.Parse(await host.Http.GetStringAsync("/api/openapi.json", TestContext.Current.CancellationToken))!;
        var untyped = (
            from path in served["paths"]!.AsObject()
            from operation in path.Value!.AsObject()
            from response in operation.Value!["responses"]!.AsObject()
            from content in response.Value!["content"]?.AsObject() ?? []
            let schema = content.Value!["schema"]?.AsObject()
            where schema is null || schema.Count == 0
            select $"{operation.Key.ToUpperInvariant()} {path.Key} {response.Key}").ToList();
        Assert.Empty(untyped);
    }
}
