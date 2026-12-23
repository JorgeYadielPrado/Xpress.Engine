using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Drops;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Removals;

/// <summary>Lo quita por detrás. Se vuelve a mirar qué hay: pudo cambiar desde que se confirmó. El destino del que no se puede se deja.</summary>
internal sealed class StartRemoval : IEndpoint
{
    /// <param name="Operation">No viene si no había nada que quitar.</param>
    /// <param name="Targets">De cuántos destinos se quita algo.</param>
    internal sealed record Response(long? Operation, int Targets);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/removals", HandleAsync)
        .WithName("startRemoval").WithSummary("Takes out of the targets what those paths left in them, in the background.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<Response>> HandleAsync(CopyRequest request, FileExplorer explorer, TargetFinder targets, DropRules rules, SeenDevices devices, RunningOperations operations, CancellationToken cancel)
    {
        var from = await targets.FindAsync(request.Targets);
        if (!from.Ok) return from.Error;
        var plans = (await explorer.PlanRemovalAsync(request.Paths, from.Data, await rules.OptionsAsync(request), cancel))
            .Where(p => p.Problem is null && p.Files.Count + p.InWork.Count > 0 && devices.RefusesDelete([p.Root]) is null).ToList();
        return new Response(plans.Count == 0 ? null : operations.Add(explorer.Remove(plans)).Operation, plans.Count);
    }
}
