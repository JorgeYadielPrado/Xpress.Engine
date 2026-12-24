using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Xpress.Engine.Server.Shared;

/// <summary>El contrato de la API (OpenAPI): sale del código.</summary>
internal static class Contract
{
    public static IServiceCollection AddContract(this IServiceCollection services) => services.AddOpenApi(o =>
    {
        o.CreateSchemaReferenceId = SchemaName;
        o.AddDocumentTransformer((document, _, _) =>
        {
            document.Info = new OpenApiInfo { Title = "Xpress.Engine", Version = "v1" };
            return Task.CompletedTask;
        });
        o.AddOperationTransformer(NameParametersAsync);
    });

    /// <summary>Los nombres, como en el JSON, y un <see cref="Choice{T}"/> dice qué opciones hay: si no, saldría como un texto cualquiera.</summary>
    private static async Task NameParametersAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancel)
    {
        foreach (var described in context.Description.ParameterDescriptions)
        {
            if (operation.Parameters?.FirstOrDefault(p => p.Name == described.Name) is not OpenApiParameter parameter)
            {
                continue;
            }

            parameter.Name = JsonNamingPolicy.CamelCase.ConvertName(described.Name);
            if (described.ParameterDescriptor?.ParameterType is not { } given)
            {
                continue;
            }

            if ((Nullable.GetUnderlyingType(given) ?? given) is { IsGenericType: true } type && type.GetGenericTypeDefinition() == typeof(Choice<>))
            {
                parameter.Schema = await context.GetOrCreateSchemaAsync(type.GetGenericArguments()[0], null, cancel);
            }
        }
    }

    /// <summary>
    /// «Request» de <c>StartCopy</c> sale en el contrato como «StartCopyRequest» (cada fichero llama a los suyos igual), y un
    /// resultado con datos, como «ResultOf» y lo que trae.
    /// </summary>
    private static string? SchemaName(JsonTypeInfo type) =>
        type.Type.IsNested || type.Type.IsGenericType && type.Type.GetGenericTypeDefinition() == typeof(Result<>) ? NameOf(type.Type) : OpenApiOptions.CreateDefaultSchemaReferenceId(type);

    private static string NameOf(Type type) =>
        type.IsGenericType ? type.Name.Split('`')[0] + "Of" + string.Concat(type.GetGenericArguments().Select(NameOf)) : type.DeclaringType?.Name + type.Name;
}
