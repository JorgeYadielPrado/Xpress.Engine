using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.NoRoom;

/// <summary>Vacía la lista de lo que no cupo.</summary>
internal sealed class ClearNoRoom : IEndpoint
{
    internal sealed record Response(int Removed);

    public void Map(IEndpointRouteBuilder api) => api.MapDelete("/targets/{id:int}/no-room", HandleAsync)
        .WithName("clearNoRoom").WithSummary("Empties the list of what did not fit.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result<Response>> HandleAsync(int id, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok) return target.Error;
        return new Response(await target.Data.NoRoom.ClearAsync());
    }
}
