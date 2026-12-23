namespace Xpress.Engine.Server.Next.Shared;

/// <summary>Encuentra todas las rutas al arrancar.</summary>
internal static class EndpointDiscovery
{
    /// <summary>
    /// Mapea cada <see cref="IEndpoint"/>, en orden de nombre (el contrato sale siempre igual). Su carpeta dice lo demás: la
    /// de <c>Modules/Copy/Features/Targets</c> cuelga de <c>/copy</c> y lleva la etiqueta «Copy/Targets».
    /// </summary>
    public static void MapEndpoints(this IEndpointRouteBuilder api)
    {
        var found = typeof(IEndpoint).Assembly.GetTypes()
            .Where(t => t.IsClass && t.IsAssignableTo(typeof(IEndpoint)))
            .OrderBy(t => t.FullName, StringComparer.Ordinal);
        foreach (var type in found)
        {
            var (module, feature) = PlaceOf(type);
            ((IEndpoint)Activator.CreateInstance(type)!).Map(api.MapGroup($"/{module.ToLowerInvariant()}").WithTags($"{module}/{feature}"));
        }
    }

    private static (string Module, string Feature) PlaceOf(Type type)
    {
        var parts = type.Namespace!.Split('.');
        return (parts[Array.IndexOf(parts, "Modules") + 1], parts[^1]);
    }
}
