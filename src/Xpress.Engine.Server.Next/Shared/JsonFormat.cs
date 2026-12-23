using System.Text.Json;
using System.Text.Json.Serialization;

namespace Xpress.Engine.Server.Next.Shared;

/// <summary>Cómo se escribe y se lee el JSON de la API.</summary>
internal static class JsonFormat
{
    public static IServiceCollection AddJsonFormat(this IServiceCollection services) => services.ConfigureHttpJsonOptions(o =>
    {
        var json = o.SerializerOptions;
        json.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        json.NumberHandling = JsonNumberHandling.Strict;
        json.RespectNullableAnnotations = true;              // lo que el contrato no deja faltar, no falta
        json.RespectRequiredConstructorParameters = true;
        json.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
    });
}
