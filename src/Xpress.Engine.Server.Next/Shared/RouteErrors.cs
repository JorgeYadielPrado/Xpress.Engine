namespace Xpress.Engine.Server.Next.Shared;

/// <summary>Declara en el contrato los errores que da una ruta, siempre con <see cref="ApiError"/>.</summary>
internal static class RouteErrors
{
    public static RouteHandlerBuilder Fails(this RouteHandlerBuilder route, params int[] statuses)
    {
        foreach (var status in statuses) route.Produces<ApiError>(status);
        return route;
    }
}
