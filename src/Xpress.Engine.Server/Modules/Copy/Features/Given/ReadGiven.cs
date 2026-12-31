using System.Globalization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core.Features;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Modules.Copy.Shared.Computers;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Given;

/// <summary>
/// Lo que lleva dentro un fichero que se dio, tal cual. Si cambia mientras se lee, la respuesta se corta antes del final.
/// </summary>
internal sealed class ReadGiven : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/given/content", HandleAsync)
        .WithName("readGiven").WithSummary("The bytes of a given file, from one of them on.")
        .Produces<Stream>(StatusCodes.Status200OK, GivenContent.Type)
        .Fails(StatusCodes.Status403Forbidden, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    /// <param name="from">Desde qué byte; sin él, desde el principio.</param>
    private static async Task HandleAsync(string name, long? from, HttpContext context, GivenPaths given, CopyErrors errors)
    {
        if (given.Find(name) is not { } path)
        {
            await context.AnswerAsync(errors.NotGiven);
            return;
        }

        if (GivenReader.Look(path) is not { IsFolder: false } seen)
        {
            await context.AnswerAsync(errors.PathNotFound);
            return;
        }

        await using var file = GivenReader.Open(path);
        file.Position = Math.Clamp(from ?? 0, 0, seen.Length);
        // Si el otro pausa la copia deja de leer, y eso no es una conexión colgada.
        context.Features.GetRequiredFeature<IHttpMinResponseDataRateFeature>().MinDataRate = null;
        context.Response.ContentType = GivenContent.Type;
        context.Response.ContentLength = seen.Length - file.Position;
        if (seen.LastWriteUtc is { } date)
        {
            context.Response.Headers[GivenContent.LastWrite] = date.ToString("O", CultureInfo.InvariantCulture);
        }

        if (!await GivenReader.SendAsync(file, seen, context.Response.Body, context.RequestAborted))
        {
            context.Abort();
        }
    }
}
