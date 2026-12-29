using Xpress.Engine.Convert;
using Xpress.Engine.Server.Modules.Convert.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Convert.Features.Carrying;

/// <summary>Sigue aquí con una cola guardada en otro equipo. Dónde sale lo dice quien lo pide: aquí las carpetas son otras.</summary>
internal sealed class LoadQueueFile : IEndpoint
{
    /// <param name="Folder">La carpeta, con <c>folder</c>.</param>
    internal sealed record Request(string Path, CarryPlace Place, string? Folder = null);

    /// <param name="Added">Los que entraron en la cola.</param>
    /// <param name="Prepared">Los que se preparan, también los que ya se preparaban.</param>
    /// <param name="Already">Los que ya estaban convertidos, o en la cola.</param>
    /// <param name="Missing">Los que no se encuentran.</param>
    /// <param name="Refused">Los que saldrían encima de su original.</param>
    internal sealed record Response(int Added, int Prepared, int Already, int Missing, int Refused);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/queue-file/load", HandleAsync)
        .WithName("loadQueueFile").WithSummary("Queues what is left of a saved queue, prepares what was being prepared, skips what is already converted and keeps the file up to date from here on.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);

    private static async Task<Result<Response>> HandleAsync(Request request, ConvertEngine engine, ConvertErrors errors)
    {
        if (!Path.IsPathFullyQualified(request.Path))
        {
            return errors.Invalid("path");
        }

        if (request.Place == CarryPlace.Folder && !Path.IsPathFullyQualified(request.Folder ?? ""))
        {
            return errors.Invalid("folder");
        }

        var (load, problem) = await engine.Carrier.LoadAsync(request.Path, request.Place, request.Folder);
        return load is null ? errors.Of(problem!.Value) : new Response(load.Added, load.Prepared, load.Already, load.Missing, load.Refused);
    }
}
