using Microsoft.AspNetCore.Diagnostics;
using Xpress.Engine.Explorer;
using Xpress.Engine.Explorer.Devices;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Shared;

/// <summary>Lo que el explorador no acepta o no puede hacer, con su código, y lo que no deja hacer el sistema.</summary>
internal sealed class ExplorerErrorHandler(ServerTexts texts) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception error, CancellationToken cancel)
    {
        if (Texts.CodeOf(error) is { } code)
        {
            await context.AnswerAsync(new Error(StatusOf(error, code), code, error.Message));
        }
        else if (error is UnauthorizedAccessException)
        {
            await context.AnswerAsync(texts.Error(StatusCodes.Status409Conflict, "AccessDenied"));
        }
        else if (DiskDamage.IsSaidBy(error))
        {
            await context.AnswerAsync(new Error(StatusCodes.Status503ServiceUnavailable, "DeviceDamaged", error.Message));
        }
        else if (error is IOException and not BadHttpRequestException)
        {
            await context.AnswerAsync(new Error(StatusCodes.Status503ServiceUnavailable, "DeviceFailed", error.Message));   // lo dice el sistema o el celular
        }
        else
        {
            return false;
        }

        return true;
    }

    private static int StatusOf(Exception error, string code) => error switch
    {
        ArgumentException => StatusCodes.Status400BadRequest,
        FileNotFoundException or DirectoryNotFoundException => StatusCodes.Status404NotFound,
        InvalidOperationException => StatusCodes.Status409Conflict,
        _ when code == nameof(TextKey.AlreadyExists) => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status503ServiceUnavailable,
    };
}
