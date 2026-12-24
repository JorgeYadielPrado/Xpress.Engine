namespace Xpress.Engine.Server.Shared;

/// <summary>El único que pone el código HTTP de un resultado.</summary>
internal static class ResultStatus
{
    /// <summary>En todas las rutas del grupo.</summary>
    public static RouteGroupBuilder WithResultStatus(this RouteGroupBuilder api) => api.AddEndpointFilter(async (context, next) =>
    {
        var answer = await next(context);
        if (answer is IResultWithError { Error: { } error })
        {
            context.HttpContext.Response.StatusCode = error.Status;
        }

        return answer;
    });

    /// <summary>Contesta un error desde fuera de una ruta.</summary>
    public static Task AnswerAsync(this HttpContext context, Error error)
    {
        context.Response.StatusCode = error.Status;
        return context.Response.WriteAsJsonAsync<Result>(error, context.RequestAborted);
    }
}
