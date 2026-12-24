using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Operations;

/// <summary>Para una operación: lo hecho, hecho está. Contesta cuando ya ha parado. Una terminada se quita de la lista.</summary>
internal sealed class CancelOperation : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapDelete("/operations/{id:long}", HandleAsync)
        .WithName("cancelOperation").WithSummary("Stops an operation and answers once it has stopped; one that ended is forgotten.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result> HandleAsync(long id, RunningOperations operations)
    {
        var found = operations.Find(id);
        if (!found.Ok)
        {
            return found.Error;
        }

        if (found.Data.Work.State == OperationState.Done)
        {
            operations.Forget(id);
        }

        found.Data.Work.Cancel();
        await found.Data.Work.Completion;
        return Result.Done;
    }
}
