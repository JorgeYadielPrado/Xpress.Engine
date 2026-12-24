using Xpress.Engine.Server.Modules.Copy.Shared.Drops;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Copies;

/// <summary>Tira rutas a unos destinos. Vuelve al momento: la copia sigue sola.</summary>
internal sealed class StartCopy : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPost("/copies", HandleAsync)
        .WithName("startCopy").WithSummary("Copies or moves paths to some targets.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict);

    private static Task<Result<CopyStarted>> HandleAsync(CopyRequest request, DropStarter starter) => starter.StartAsync(request);
}
