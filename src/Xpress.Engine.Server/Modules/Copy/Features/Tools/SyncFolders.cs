using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Tools;

/// <summary>Hace esos pasos por detrás: borra lo que se dijo y copia lo demás. Donde no se deja borrar, no.</summary>
internal sealed class SyncFolders : IEndpoint
{
    /// <param name="Steps">Los de la vista previa, cambiados o no. Lo que no venga no se toca.</param>
    /// <param name="ToTrash">Lo que se borra va a la papelera.</param>
    internal sealed record Request(IReadOnlyList<SyncStepView> Steps, bool ToTrash = false);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/tools/compare/{id:long}/sync", HandleAsync)
        .WithName("syncFolders").WithSummary("Does those steps in the background.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<OperationStarted>> HandleAsync(long id, Request request, FileExplorer explorer, SeenDevices devices, RunningOperations operations)
    {
        var found = await operations.FoundAsync<Comparison>(id);
        if (!found.Ok)
        {
            return found.Error;
        }

        var actions = request.Steps.DistinctBy(s => s.Path).ToDictionary(s => s.Path, s => s.Action);
        List<SyncStep> steps = [.. found.Data.All.Where(d => actions.ContainsKey(d.Path)).Select(d => new SyncStep(d, actions[d.Path]))];
        string[] deletesIn = [.. steps.Select(s => s.Action switch { SyncAction.DeleteLeft => found.Data.Left, SyncAction.DeleteRight => found.Data.Right, _ => "" }).Where(f => f.Length > 0).Distinct()];
        if (devices.RefusesDelete(deletesIn) is { } refused)
        {
            return refused;
        }

        return operations.Add(explorer.Tools.Sync(found.Data, steps, request.ToTrash));
    }
}
