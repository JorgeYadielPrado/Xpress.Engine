using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Targets;

/// <summary>Mira en el disco si sigue ahí lo que se copió: lo que se borró por fuera deja de contar.</summary>
internal sealed class RefreshTarget : IEndpoint
{
    /// <summary>Lo que hay ahora de lo copiado.</summary>
    internal sealed record Response(int Files, long Bytes);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/targets/{id:int}/refresh", HandleAsync)
        .WithName("refreshTarget").WithSummary("Looks at the disk again: what was deleted from outside no longer counts.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result<Response>> HandleAsync(int id, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok)
        {
            return target.Error;
        }

        var there = await target.Data.RefreshAsync();
        return new Response(there.Files, there.Bytes);
    }
}
