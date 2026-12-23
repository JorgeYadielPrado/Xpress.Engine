namespace Xpress.Engine.Server.Next.Shared;

/// <summary>Encuentra todas las rutas al arrancar.</summary>
internal static class EndpointDiscovery
{
    /// <summary>Mapea cada <see cref="IEndpoint"/>, en orden de nombre (el contrato sale siempre igual) y con su feature de etiqueta.</summary>
    public static void MapEndpoints(this IEndpointRouteBuilder api)
    {
        var found = typeof(IEndpoint).Assembly.GetTypes()
            .Where(t => t.IsClass && t.IsAssignableTo(typeof(IEndpoint)))
            .OrderBy(t => t.FullName, StringComparer.Ordinal);
        foreach (var type in found)
            ((IEndpoint)Activator.CreateInstance(type)!).Map(api.MapGroup("").WithTags(FeatureOf(type)));
    }

    private static string FeatureOf(Type type) => type.Namespace!.Split('.')[^1];
}
