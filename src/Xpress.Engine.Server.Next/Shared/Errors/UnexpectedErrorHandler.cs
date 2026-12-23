using Microsoft.AspNetCore.Diagnostics;

namespace Xpress.Engine.Server.Next.Shared.Errors;

/// <summary>Lo que nadie previó: el error entero va al registro del servidor, y a la app, solo que algo salió mal.</summary>
internal sealed class UnexpectedErrorHandler(ServerTexts texts, ILogger<UnexpectedErrorHandler> log) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception error, CancellationToken cancel)
    {
        log.LogError(error, "{Method} {Path}", context.Request.Method, context.Request.Path);
        await context.AnswerAsync(texts.Error(ErrorCode.Unexpected));
        return true;
    }
}
