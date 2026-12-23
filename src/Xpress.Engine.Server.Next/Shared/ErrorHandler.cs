using Microsoft.AspNetCore.Diagnostics;
using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Server.Next.Shared;

/// <summary>El único sitio que convierte un error en respuesta: el mismo error sale igual en todas las rutas.</summary>
internal sealed class ErrorHandler(CopyEngine engine, ServerTexts texts, ILogger<ErrorHandler> log) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception error, CancellationToken cancel)
    {
        var (status, body) = error switch
        {
            NotFoundException missing => (StatusCodes.Status404NotFound, texts.Error(missing.Code)),
            BadHttpRequestException => (StatusCodes.Status400BadRequest, texts.Error(ErrorCode.InvalidRequest)),
            _ when Texts.CodeOf(error) is { } code => (StatusOf(error), new ApiError(code, engine.Describe(error))),
            _ => (StatusCodes.Status500InternalServerError, texts.Error(ErrorCode.Unexpected)),
        };
        if (status == StatusCodes.Status500InternalServerError) log.LogError(error, "{Path}", context.Request.Path);
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(body, cancel);
        return true;
    }

    /// <summary>Un error del motor: lo que se pidió está mal, ahora no se puede, o el dispositivo no contesta.</summary>
    private static int StatusOf(Exception error) => error switch
    {
        ArgumentException => StatusCodes.Status400BadRequest,
        InvalidOperationException => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status503ServiceUnavailable,
    };
}
