using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Modules.Copy.Shared.Computers;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Given;

/// <summary>Deja que otro equipo lea unas cosas de este, y lo de dentro. Nada más.</summary>
internal sealed class GivePaths : IEndpoint
{
    internal sealed record Request(IReadOnlyList<string> Paths);

    /// <param name="Names">Cómo se llama cada una para el otro equipo, en el mismo orden. Allí su ruta es «computer://», el id de este, «/» y esto.</param>
    /// <param name="Disks">En qué discos están: hay que decírselos al otro al conectarlo.</param>
    internal sealed record Response(IReadOnlyList<string> Names, IReadOnlyList<string> Disks);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/given", HandleAsync)
        .WithName("givePaths").WithSummary("Lets another computer read some paths of this one, and what is inside them.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static async Task<Result<Response>> HandleAsync(Request request, GivenPaths given, CopyErrors errors)
    {
        if (request.Paths.Any(p => DevicePath.IsAddress(p) || !Path.IsPathFullyQualified(p)))
        {
            return errors.OnlyFromDisks;
        }

        if (!request.Paths.All(Path.Exists))
        {
            return errors.PathNotFound;
        }

        var names = await given.AddAsync(request.Paths);
        return new Response(names, [.. names.Select(n => n.Split('/')[0]).Distinct()]);
    }
}
