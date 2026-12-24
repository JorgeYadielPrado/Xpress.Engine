using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Modules.Copy.Shared.Drops;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Copies;

/// <summary>Lo que haría una copia en cada destino, sin tocar nada: para confirmar antes, porque borrar no se deshace.</summary>
internal sealed class PreviewCopy : IEndpoint
{
    /// <param name="Folders">Las carpetas en las que se borraría lo que sobra; fuera de ellas no se toca nada.</param>
    /// <param name="Refused">Por qué ese destino no se tocaría, para decidir.</param>
    /// <param name="Reason">Lo mismo, para enseñarlo.</param>
    internal sealed record Plan(
        int Target, IReadOnlyList<string> Folders, IReadOnlyList<SyncFile> Delete, IReadOnlyList<SyncMove> Move, IReadOnlyList<SyncFile> Copy, ReasonCode? Refused, string? Reason);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/copies/preview", HandleAsync)
        .WithName("previewCopy").WithSummary("What a copy would do in each target, without doing it.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<List<Plan>>> HandleAsync(CopyRequest request, CopyEngine engine, TargetFinder targets, DropRules rules, CancellationToken cancel)
    {
        var to = await targets.FindAsync(request.Targets);
        if (!to.Ok)
        {
            return to.Error;
        }

        var plans = await engine.Preview.PlanSyncAsync(request.Paths, to.Data, await rules.OptionsAsync(request), cancel);
        return plans.Select(p => new Plan(p.TargetId.Value, p.Scopes, p.Delete, p.Move, p.Copy, p.Refused, p.Reason)).ToList();
    }
}
