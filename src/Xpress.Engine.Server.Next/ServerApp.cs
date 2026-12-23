using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Features.Copies;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next;

/// <summary>Monta el servidor: el motor, cómo se escribe el JSON, los errores y las rutas de cada función.</summary>
internal static class ServerApp
{
    /// <summary>Un servidor para ese motor, que cierra con él. Solo escucha en este equipo. Puerto 0: uno libre.</summary>
    public static WebApplication Build(CopyEngine engine, int port)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, port));
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddSingleton(_ => engine);   // con factoría: el servidor lo cierra al parar
        builder.Services.AddSingleton<RunningCopies>();
        builder.Services.AddSingleton<TargetFinder>();
        builder.Services.AddErrorHandling();
        builder.Services.ConfigureHttpJsonOptions(o => Configure(o.SerializerOptions));
        builder.Services.AddOpenApi(o =>
        {
            o.CreateSchemaReferenceId = SchemaName;
            o.AddDocumentTransformer((document, _, _) =>
            {
                document.Info = new OpenApiInfo { Title = "Xpress.Engine", Version = "v1" };
                return Task.CompletedTask;
            });
        });

        var app = builder.Build();
        app.Services.GetRequiredService<CopyEngine>();   // desde ya es suyo: se cierra aunque nadie pida nada
        app.UseErrorHandling();
        app.MapOpenApi("/v1/openapi.json");
        app.MapGroup("/v1").WithResultStatus().MapEndpoints();
        return app;
    }

    /// <summary>
    /// «Request» de <c>StartCopy</c> sale en el contrato como «StartCopyRequest» (cada fichero llama a los suyos igual), y un
    /// resultado con datos, como «ResultOf» y lo que trae.
    /// </summary>
    private static string? SchemaName(JsonTypeInfo type) =>
        type.Type.IsNested || type.Type.IsGenericType && type.Type.GetGenericTypeDefinition() == typeof(Result<>) ? NameOf(type.Type) : OpenApiOptions.CreateDefaultSchemaReferenceId(type);

    private static string NameOf(Type type) =>
        type.IsGenericType ? type.Name.Split('`')[0] + "Of" + string.Concat(type.GetGenericArguments().Select(NameOf)) : type.DeclaringType?.Name + type.Name;

    private static void Configure(JsonSerializerOptions json)
    {
        json.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        json.NumberHandling = JsonNumberHandling.Strict;
        json.RespectNullableAnnotations = true;              // lo que el contrato no deja faltar, no falta
        json.RespectRequiredConstructorParameters = true;
        json.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
    }
}
