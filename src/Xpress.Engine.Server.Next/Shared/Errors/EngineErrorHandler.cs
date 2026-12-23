using Microsoft.AspNetCore.Diagnostics;
using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Server.Next.Shared.Errors;

/// <summary>Lo que el motor no acepta o no puede hacer: con su código y su texto.</summary>
internal sealed class EngineErrorHandler(CopyEngine engine) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception error, CancellationToken cancel)
    {
        if (Texts.CodeOf(error) is not { } code) return false;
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
