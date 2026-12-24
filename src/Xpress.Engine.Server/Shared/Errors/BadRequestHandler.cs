using Microsoft.AspNetCore.Diagnostics;

namespace Xpress.Engine.Server.Shared.Errors;

/// <summary>Una petición mal hecha: el JSON está roto, falta un dato o no es de los que valen.</summary>
internal sealed class BadRequestHandler(ServerTexts texts) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception error, CancellationToken cancel)
    {
        if (error is not BadHttpRequestException bad)
        {
            return false;
        }

        await context.AnswerAsync(texts.Error(ErrorCode.InvalidRequest) with { Fields = BadFields.Of(bad, texts) });
        return true;
    }
}
