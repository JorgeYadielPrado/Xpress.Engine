namespace Xpress.Engine.Server.Shared.Errors;

/// <summary>Declara en el contrato los errores que da una ruta: siempre un <see cref="Result"/>.</summary>
internal static class RouteErrors
{
    public static RouteHandlerBuilder Fails(this RouteHandlerBuilder route, params int[] statuses)
    {
        foreach (var status in statuses)
        {
            route.Produces<Result>(status);
        }

        return route;
    }
}
