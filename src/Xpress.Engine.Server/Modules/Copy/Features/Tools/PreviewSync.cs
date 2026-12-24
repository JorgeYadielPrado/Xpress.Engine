using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Tools;

/// <summary>Lo que habría que hacer para igualar las dos carpetas. En lo dudoso propone no tocar nada.</summary>
internal sealed class PreviewSync : IEndpoint
{
    /// <param name="DeleteExtra">Borrar de un lado lo que el otro no tiene.</param>
    internal sealed record Request(SyncWay Way, bool DeleteExtra = false);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/tools/compare/{id:long}/preview", HandleAsync)
        .WithName("previewSync").WithSummary("What it would take to make both folders equal.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<List<SyncStepView>>> HandleAsync(long id, Request request, RunningOperations operations)
    {
        var found = await operations.FoundAsync<Comparison>(id);
        if (!found.Ok)
        {
            return found.Error;
        }

        return FileTools.PlanSync(found.Data, request.Way, request.DeleteExtra).Select(s => new SyncStepView(s.Difference.Path, s.Action)).ToList();
    }
}
