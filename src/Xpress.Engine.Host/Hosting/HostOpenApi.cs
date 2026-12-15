using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Xpress.Engine.Host.Hosting;

/// <summary>
/// El documento OpenAPI del host: todos sus endpoints, con el error común <c>{ error, code }</c>
/// (<see cref="HostError"/>). Se sirve en <see cref="Path"/>; <c>docs/site/openapi.json</c> es su
/// copia, que un test mantiene al día.
/// </summary>
internal static class HostOpenApi
{
    public const string Path = "/api/openapi.json";

    public static IServiceCollection AddXpressEngineOpenApi(this IServiceCollection services) =>
        services.AddOpenApi(o => o.AddDocumentTransformer((document, _, _) =>
        {
            document.Info = new OpenApiInfo { Title = nameof(Xpress) + "." + nameof(Engine) + "." + nameof(Host), Version = "v1" };
            // El servidor cambia en cada arranque (puerto libre): el documento no lo fija.
            document.Servers = [];
            document.Components ??= new OpenApiComponents();
            document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
            document.Components.Schemas[nameof(HostError)] = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Required = new HashSet<string> { "error", "code" },
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    ["error"] = new OpenApiSchema { Type = JsonSchemaType.String },
                    ["code"] = new OpenApiSchema { Type = JsonSchemaType.String },
                },
            };
            return Task.CompletedTask;
        }));
}
