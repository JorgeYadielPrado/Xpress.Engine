using Microsoft.AspNetCore.Diagnostics;
using Xpress.Engine.Copy;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Shared;

/// <summary>Lo que el motor no acepta o no puede hacer: con su código y su texto.</summary>
internal sealed class CopyErrorHandler(CopyEngine engine) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception error, CancellationToken cancel)
    {
        // El explorador envuelve los del motor cuando le pide permiso.
        if (error.InnerException is { } inner && Texts.CodeOf(inner) is not null)
        {
            error = inner;
        }

        if (Texts.CodeOf(error) is not { } code)
        {
            return false;
        }

        await context.AnswerAsync(new Error(StatusOf(error), code, engine.Describe(error)));
        return true;
    }

    /// <summary>Lo que se pidió está mal, ahora no se puede, o el dispositivo no contesta.</summary>
    private static int StatusOf(Exception error) => error switch
    {
        ArgumentException => StatusCodes.Status400BadRequest,
        InvalidOperationException => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status503ServiceUnavailable,
    };
}
