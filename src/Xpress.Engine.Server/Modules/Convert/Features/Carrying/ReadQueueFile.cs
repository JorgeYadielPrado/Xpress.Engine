using Xpress.Engine.Convert.Carrying;
using Xpress.Engine.Server.Modules.Convert.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Convert.Features.Carrying;

/// <summary>Qué trae una cola guardada, sin añadir nada.</summary>
internal sealed class ReadQueueFile : IEndpoint
{
    internal sealed record Request(string Path);

    /// <param name="Found">Cuántos se encuentran aquí.</param>
    /// <param name="Missing">Los nombres de los que no.</param>
    /// <param name="MissingImages">Las marcas de agua que no están en este equipo.</param>
    /// <param name="CanStay">Puede salir donde salía, en el disco del fichero.</param>
    internal sealed record Response(int Found, IReadOnlyList<string> Missing, IReadOnlyList<string> MissingImages, bool CanStay);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/queue-file/read", HandleAsync)
        .WithName("readQueueFile").WithSummary("Tells what a saved queue brings and what of it is not on this computer, without adding anything.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);

    private static async Task<Result<Response>> HandleAsync(Request request, ConvertErrors errors, CancellationToken cancel)
    {
        if (!Path.IsPathFullyQualified(request.Path))
        {
            return errors.Invalid("path");
        }

        var (look, problem) = await QueueCarrier.LookAsync(request.Path, cancel);
        return look is null ? errors.Of(problem!.Value) : new Response(look.Found, look.Missing, look.MissingImages, look.CanStay);
    }
}
