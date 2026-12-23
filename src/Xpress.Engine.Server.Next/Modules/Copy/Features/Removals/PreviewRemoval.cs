using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Drops;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Removals;

/// <summary>Quitar tirando: con lo mismo que se tiraría, lo que se quitaría de cada destino. No toca nada.</summary>
internal sealed class PreviewRemoval : IEndpoint
{
    /// <param name="Files">Lo que se quita del disco: solo lo que es el mismo fichero.</param>
    /// <param name="Different">Se llama igual pero es otro: se queda.</param>
    /// <param name="Missing">Los que no están allí.</param>
    /// <param name="InWork">Los que aún esperan o se copian: se cancelan.</param>
    /// <param name="Unread">Lo tirado que no se pudo mirar: de eso no se quita nada.</param>
    /// <param name="Refused">Por qué de ese destino no se puede quitar nada.</param>
    internal sealed record Plan(int Target, int Files, long Bytes, IReadOnlyList<string> Different, int Missing, int InWork, IReadOnlyList<Failure> Unread, string? Refused);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/removals/preview", HandleAsync)
        .WithName("previewRemoval").WithSummary("What dropping these paths to remove them would take out of each target.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<List<Plan>>> HandleAsync(CopyRequest request, FileExplorer explorer, TargetFinder targets, DropRules rules, SeenDevices devices, CancellationToken cancel)
    {
        var from = await targets.FindAsync(request.Targets);
        if (!from.Ok) return from.Error;
        var plans = await explorer.PlanRemovalAsync(request.Paths, from.Data, await rules.OptionsAsync(request), cancel);
        return plans.Select(p => new Plan(p.Target.Value, p.Files.Count, p.Bytes, [.. p.Different.Select(d => d.Path)], p.Missing, p.InWork.Count, Failure.Of(p.Unread),
            p.Problem ?? devices.RefusesDelete([p.Root])?.Message)).ToList();
    }
}
