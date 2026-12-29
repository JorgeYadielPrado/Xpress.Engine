using Xpress.Engine.Convert;
using Xpress.Engine.Server.Modules.Convert.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Convert.Features.Carrying;

/// <summary>Qué trae una cola guardada, sin añadir nada.</summary>
internal sealed class ReadQueueFile : IEndpoint
{
    internal sealed record Request(string Path);

    /// <param name="Found">Cuántos de los que faltan por convertir se encuentran aquí.</param>
    /// <param name="Drafts">Cuántos de los que se preparaban se encuentran aquí.</param>
    /// <param name="OtherProfile">Cuántos de esos llevan un perfil que este equipo no tiene: se prepararán con el de todos.</param>
    /// <param name="Missing">Los nombres de los que no se encuentran, de unos y de otros.</param>
    /// <param name="MissingImages">Las marcas de agua que no están en este equipo.</param>
    /// <param name="CanStay">Puede salir donde salía, en el disco del fichero.</param>
    internal sealed record Response(int Found, int Drafts, int OtherProfile, IReadOnlyList<string> Missing, IReadOnlyList<string> MissingImages, bool CanStay);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/queue-file/read", HandleAsync)
        .WithName("readQueueFile").WithSummary("Tells what a saved queue brings and what of it is not on this computer, without adding anything.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);

    private static async Task<Result<Response>> HandleAsync(Request request, ConvertEngine engine, ConvertErrors errors, CancellationToken cancel)
    {
        if (!Path.IsPathFullyQualified(request.Path))
        {
            return errors.Invalid("path");
        }

        var (look, problem) = await engine.Carrier.LookAsync(request.Path, cancel);
        return look is null ? errors.Of(problem!.Value) : new Response(look.Found, look.Drafts, look.OtherProfile, look.Missing, look.MissingImages, look.CanStay);
    }
}
