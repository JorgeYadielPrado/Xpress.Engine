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
        // saltos «\r\n» (o «\r» sueltos) dentro de los textos. El documento escrito es el mismo en todos los sistemas.
        var document = WithUnixLineBreaks(JsonNode.Parse(served)!);
        // El sangrado usa por defecto el salto del sistema (CRLF en Windows): el escrito siempre va con «\n».
        var pretty = document.ToJsonString(new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }) + "\n";
        var file = Path.Combine(PublicApiTests.RepoRoot(), "docs", "site", "openapi.json");
        var written = File.Exists(file) ? (await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).ReplaceLineEndings("\n") : "";

        if (written == pretty) return;
        await File.WriteAllTextAsync(file, pretty, TestContext.Current.CancellationToken);
        // La primera línea distinta, para ver qué cambió también donde no se puede mirar el diff (la CI).
        var a = written.Split('\n');
        var b = pretty.Split('\n');
        var line = Enumerable.Range(0, Math.Min(a.Length, b.Length)).FirstOrDefault(i => a[i] != b[i], Math.Min(a.Length, b.Length));
        string At(string[] lines) => line < lines.Length ? lines[line] : "(fin)";
        Assert.Fail($"El documento OpenAPI cambió: se reescribió docs/site/openapi.json. Revisa el diff y vuelve a pasar el test.\n"
            + $"Línea {line + 1}:\n  escrito: {At(a)}\n  servido: {At(b)}");
    }

    /// <summary>Los textos del documento con saltos «\n», sean del sistema que sean.</summary>
    private static JsonNode WithUnixLineBreaks(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj.ToList())
                    if (value is not null) obj[key] = WithUnixLineBreaks(value.DeepClone());
                return obj;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                    if (array[i] is { } item) array[i] = WithUnixLineBreaks(item.DeepClone());
                return array;
            case JsonValue value when value.TryGetValue<string>(out var text) && text.Contains('\r'):
                return JsonValue.Create(text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'))!;
            default:
                return node;
        }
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
