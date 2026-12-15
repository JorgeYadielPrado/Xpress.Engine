namespace Xpress.Engine.Host.Endpoints;

/// <summary>
/// Lo que responde cada endpoint, para el documento OpenAPI (del que la interfaz genera sus tipos).
/// Solo describe: no cambia ni la ruta ni el JSON.
/// </summary>
internal static class Contract
{
    /// <summary>Los errores con cuerpo <c>{ error, code }</c> (<see cref="HostError"/>) en esos códigos.</summary>
    public static RouteHandlerBuilder Fails(this RouteHandlerBuilder builder, params int[] statusCodes)
    {
        foreach (var status in statusCodes) builder.Produces<HostError>(status);
        return builder;
    }

    /// <summary>
    /// Lo que puede responder <see cref="TargetLookup.WithTarget"/>: 404 sin cuerpo si el destino no
    /// existe, 400 si el engine se niega y 409 si el dispositivo está ocupado (<see cref="BusyError"/>).
    /// </summary>
    public static RouteHandlerBuilder TargetFails(this RouteHandlerBuilder builder) => builder
        .Produces(StatusCodes.Status404NotFound)
        .Fails(StatusCodes.Status400BadRequest)
        .Produces<BusyError>(StatusCodes.Status409Conflict);

    /// <summary>200 sin cuerpo: hecho. Hace falta decirlo cuando el endpoint describe también sus errores.</summary>
    public static RouteHandlerBuilder Done(this RouteHandlerBuilder builder) =>
        builder.Produces(StatusCodes.Status200OK);

    /// <summary>404 sin cuerpo: el destino no existe.</summary>
    public static RouteHandlerBuilder NoTarget(this RouteHandlerBuilder builder) =>
        builder.Produces(StatusCodes.Status404NotFound);
}
