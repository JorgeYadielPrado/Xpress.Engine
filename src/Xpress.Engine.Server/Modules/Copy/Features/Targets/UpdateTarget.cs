using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Targets;

/// <summary>Cambia lo que venga de un destino; lo que no venga se queda como está.</summary>
internal sealed class UpdateTarget : IEndpoint
{
    /// <param name="Alias">El nombre que se le pone; vacío, se le quita. El de un dispositivo se pone en él, que lo recuerda.</param>
    /// <param name="Priority">Con más, se atiende antes. Lo normal es 0.</param>
    /// <param name="WriteMode">Cómo se escribe lo próximo que empiece.</param>
    internal sealed record Request(string? Alias = null, int? Priority = null, WriteMode? WriteMode = null);

    public void Map(IEndpointRouteBuilder api) => api.MapPatch("/targets/{id:int}", HandleAsync)
        .WithName("updateTarget").WithSummary("Changes the alias, the priority or the way of writing of a target.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static async Task<Result> HandleAsync(int id, Request request, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok)
        {
            return target.Error;
        }

        if (request.WriteMode is { } mode)
        {
            await target.Data.SetWriteModeAsync(mode);   // lo primero: es lo único que puede no valer
        }

        if (request.Alias is { } alias)
        {
            target.Data.SetAlias(alias);
        }

        if (request.Priority is { } priority)
        {
            target.Data.SetPriority(priority);
        }

        return Result.Done;
    }
}
