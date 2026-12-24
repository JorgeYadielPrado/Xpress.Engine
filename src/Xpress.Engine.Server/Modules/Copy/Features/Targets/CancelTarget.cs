using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Targets;

/// <summary>Cancela todo lo que le falta a un destino. Lo ya copiado se queda.</summary>
internal sealed class CancelTarget : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPost("/targets/{id:int}/cancel", HandleAsync)
        .WithName("cancelTarget").WithSummary("Cancels what a target has left.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result> HandleAsync(int id, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok)
        {
            return target.Error;
        }

        target.Data.Cancel();
        return Result.Done;
    }
}
