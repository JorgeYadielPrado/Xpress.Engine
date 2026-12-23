using System.Globalization;

namespace Xpress.Engine.Server.Next.Shared.Errors;

/// <summary>Pone los manejadores globales: pase lo que pase, la respuesta es un <see cref="Result"/>.</summary>
internal static class ErrorHandling
{
    /// <summary>Cada uno coge lo suyo y el último, todo lo demás: va después de los módulos, que ponen los suyos.</summary>
    /// <param name="language">El idioma de los textos, ahora.</param>
    public static IServiceCollection AddErrorHandling(this IServiceCollection services, Func<IServiceProvider, CultureInfo> language) => services
        .AddSingleton(s => new ServerTexts(() => language(s)))
        .AddExceptionHandler<BadRequestHandler>()
        .AddExceptionHandler<UnexpectedErrorHandler>()
        .Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);   // una petición mal hecha también pasa por ellos

    public static void UseErrorHandling(this WebApplication app)
    {
        var texts = app.Services.GetRequiredService<ServerTexts>();
        app.Use((context, next) =>
        {
            CultureInfo.CurrentUICulture = texts.Language;   // lo que se pide sigue por detrás en ese idioma
            return next(context);
        });
        app.UseExceptionHandler(_ => { });
        // Lo que ni siquiera llega a una ruta: no existe, o no se pide así.
        app.UseStatusCodePages(page => page.HttpContext.AnswerAsync(
            texts.Error(CodeOf(page.HttpContext.Response.StatusCode))));
    }

    private static ErrorCode CodeOf(int status) => status switch
    {
        StatusCodes.Status404NotFound => ErrorCode.RouteNotFound,
        StatusCodes.Status405MethodNotAllowed => ErrorCode.MethodNotAllowed,
        _ => ErrorCode.InvalidRequest,
    };
}
