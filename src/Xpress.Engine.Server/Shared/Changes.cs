using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.Metadata;

namespace Xpress.Engine.Server.Shared;

/// <summary>
/// Unos cambios sobre un dato (RFC 7396): lo que no viene se queda como está, y lo que viene a <c>null</c> vuelve a su valor de
/// serie. En el contrato sale como el propio dato.
/// </summary>
internal sealed class Changes<T> : IBindableFromHttpContext<Changes<T>>, IEndpointParameterMetadataProvider where T : class
{
    private readonly JsonObject _changes;

    private Changes(JsonObject changes) => _changes = changes;

    public T ApplyTo(T data, JsonSerializerOptions json)
    {
        var merged = JsonSerializer.SerializeToNode(data, json)!.AsObject();
        Merge(merged, _changes);
        try
        {
            return merged.Deserialize<T>(json)!;
        }
        catch (JsonException e) { throw Bad(e); }
    }

    static async ValueTask<Changes<T>?> IBindableFromHttpContext<Changes<T>>.BindAsync(HttpContext context, ParameterInfo parameter)
    {
        try
        {
            return await JsonNode.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted) is JsonObject changes ? new(changes) : throw Bad();
        }
        catch (JsonException) { throw Bad(); }   // no es JSON: no hay un dato al que señalar
    }

    public static void PopulateMetadata(ParameterInfo parameter, EndpointBuilder builder) =>
        builder.Metadata.Add(new AcceptsMetadata(["application/json"], typeof(T)));

    private static BadHttpRequestException Bad(JsonException? why = null) => new("Bad JSON", StatusCodes.Status400BadRequest, why!);   // sin causa también vale

    private static void Merge(JsonObject data, JsonObject changes)
    {
        foreach (var (name, value) in changes)
        {
            if (value is null)
            {
                data.Remove(name);
            }
            else if (value is JsonObject inner && data[name] is JsonObject current)
            {
                Merge(current, inner);
            }
            else
            {
                data[name] = value.DeepClone();
            }
        }
    }
}
