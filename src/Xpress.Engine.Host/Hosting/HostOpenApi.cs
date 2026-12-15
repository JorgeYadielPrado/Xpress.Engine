using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Xpress.Engine.Host.Hosting;

/// <summary>
/// El documento OpenAPI del host: todos sus endpoints, con el error común <c>{ error, code }</c>
/// (<see cref="HostError"/>) y el tipo de cada respuesta. Se sirve en <see cref="Path"/>; <c>docs/site/openapi.json</c> es su
/// copia, que un test mantiene al día.
/// </summary>
internal static class HostOpenApi
{
    public const string Path = "/api/openapi.json";

    public static IServiceCollection AddXpressEngineOpenApi(this IServiceCollection services) =>
        services.AddOpenApi(o =>
        {
            o.AddDocumentTransformer((document, _, _) =>
            {
                document.Info = new OpenApiInfo { Title = nameof(Xpress) + "." + nameof(Engine) + "." + nameof(Host), Version = "v1" };
                // El servidor cambia en cada arranque (puerto libre): el documento no lo fija.
                document.Servers = [];
                // Al final, cuando las referencias que pueden ser null ya van envueltas en oneOf.
                foreach (var schema in document.Components?.Schemas?.Values.OfType<OpenApiSchema>() ?? [])
                    RequiredUnlessNull(schema);
                return Task.CompletedTask;
            });
            o.AddSchemaTransformer((schema, context, _) =>
            {
                AllowedValuesAsEnum(schema, context);
                NumbersAsNumbers(schema);
                return Task.CompletedTask;
            });
        });

    /// <summary>
    /// Un texto con valores fijos (<see cref="System.ComponentModel.DataAnnotations.AllowedValuesAttribute"/>)
    /// sale como <c>enum</c>: la interfaz recibe la lista cerrada (estados, tipos, modos…).
    /// </summary>
    private static void AllowedValuesAsEnum(OpenApiSchema schema, OpenApiSchemaTransformerContext context)
    {
        if (context.JsonPropertyInfo?.AttributeProvider?.GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.AllowedValuesAttribute), true)
            is not [System.ComponentModel.DataAnnotations.AllowedValuesAttribute allowed, ..]) return;
        schema.Enum = [.. allowed.Values.Select(v => v is null ? null! : System.Text.Json.Nodes.JsonValue.Create(v.ToString()!) as System.Text.Json.Nodes.JsonNode)];
    }

    /// <summary>
    /// Los números se escriben siempre como números. El serializador web también los acepta como texto
    /// al leer (<c>AllowReadingFromString</c>), y por eso el generador los describe como
    /// «número o texto»; para los clientes generados eso es ruido: aquí son solo números.
    /// </summary>
    private static void NumbersAsNumbers(OpenApiSchema schema)
    {
        if (schema.Type is not { } type || (type & JsonSchemaType.String) == 0
            || (type & (JsonSchemaType.Integer | JsonSchemaType.Number)) == 0) return;
        schema.Type = type & ~JsonSchemaType.String;
        schema.Pattern = null;
    }

    /// <summary>
    /// Lo null no se escribe (<c>WhenWritingNull</c>): una propiedad que puede ser null puede faltar, y
    /// todas las demás vienen siempre. Así el documento dice de verdad qué es opcional.
    /// </summary>
    private static void RequiredUnlessNull(OpenApiSchema schema)
    {
        if (schema.Properties is not { Count: > 0 } properties) return;
        schema.Required = properties.Where(p => !Nullable(p.Value)).Select(p => p.Key).ToHashSet();
        if (schema.Required.Count == 0) schema.Required = null;
    }

    private static bool Nullable(IOpenApiSchema schema) =>
        schema.Type is { } type && (type & JsonSchemaType.Null) != 0
        || schema.OneOf?.Any(Nullable) == true
        || schema.AnyOf?.Any(Nullable) == true;
}
