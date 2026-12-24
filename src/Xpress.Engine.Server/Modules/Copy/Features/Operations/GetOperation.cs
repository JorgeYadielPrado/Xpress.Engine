using Xpress.Engine.Server.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Operations;

/// <summary>Cómo va una operación, o cómo acabó.</summary>
internal sealed class GetOperation : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/operations/{id:long}", HandleAsync)
        .WithName("getOperation").WithSummary("How an operation goes, or how it ended.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result<OperationView>> HandleAsync(long id, RunningOperations operations)
    {
        var found = operations.Find(id);
        if (!found.Ok)
        {
            return found.Error;
        }

        return await OperationView.OfAsync(found.Data);
    }
}
