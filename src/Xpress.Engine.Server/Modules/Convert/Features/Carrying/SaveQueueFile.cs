using Xpress.Engine.Convert;
using Xpress.Engine.Server.Modules.Convert.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Convert.Features.Carrying;

/// <summary>Guarda en un fichero lo que falta por convertir y lo que se prepara, para seguir en otro equipo. Desde ahí se tiene al día solo.</summary>
internal sealed class SaveQueueFile : IEndpoint
{
    internal sealed record Request(string Path);

    /// <param name="Count">Cuántos lleva, de unos y de otros.</param>
    internal sealed record Response(int Count);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/queue-file", HandleAsync)
        .WithName("saveQueueFile").WithSummary("Writes what is left to convert and what is being prepared to a file, to go on with it on another computer, and keeps that file up to date.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);

    private static async Task<Result<Response>> HandleAsync(Request request, ConvertEngine engine, ConvertErrors errors)
    {
        if (!Path.IsPathFullyQualified(request.Path))
        {
            return errors.Invalid("path");
        }

        var (count, problem) = await engine.Carrier.SaveAsync(request.Path);
        return problem is { } one ? errors.Of(one) : new Response(count);
    }
}
