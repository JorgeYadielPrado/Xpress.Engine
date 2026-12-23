namespace Xpress.Engine.Server.Next.Shared.Errors;

/// <summary>Pone los manejadores globales: pase lo que pase, la respuesta es un <see cref="Result"/>.</summary>
internal static class ErrorHandling
{
    /// <summary>En este orden: cada uno coge lo suyo y el último, todo lo demás.</summary>
    public static IServiceCollection AddErrorHandling(this IServiceCollection services) => services
        .AddSingleton<ServerTexts>()
        .AddExceptionHandler<BadRequestHandler>()
        .AddExceptionHandler<EngineErrorHandler>()
        .AddExceptionHandler<UnexpectedErrorHandler>()
        .Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);   // una petición mal hecha también pasa por ellos

    public static void UseErrorHandling(this WebApplication app)
    {
        app.UseExceptionHandler(_ => { });
        // Lo que ni siquiera llega a una ruta: no existe, o no se pide así.
        app.UseStatusCodePages(page => page.HttpContext.AnswerAsync(
            page.HttpContext.RequestServices.GetRequiredService<ServerTexts>().Error(CodeOf(page.HttpContext.Response.StatusCode))));
    }

    private static ErrorCode CodeOf(int status) => status switch
    {
        StatusCodes.Status404NotFound => ErrorCode.RouteNotFound,
        StatusCodes.Status405MethodNotAllowed => ErrorCode.MethodNotAllowed,
        _ => ErrorCode.InvalidRequest,
    };
}
