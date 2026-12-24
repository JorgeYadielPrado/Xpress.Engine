using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Targets;

/// <summary>Dice dónde está ahora un destino desconectado: sigue con lo suyo.</summary>
internal sealed class ReconnectTarget : IEndpoint
{
    internal sealed record Request(string Path);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/targets/{id:int}/reconnect", HandleAsync)
        .WithName("reconnectTarget").WithSummary("Tells where a disconnected target is now; it goes on with its work.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result> HandleAsync(int id, Request request, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok)
        {
            return target.Error;
        }

        await target.Data.ReconnectAsync(request.Path);
        return Result.Done;
    }
}
