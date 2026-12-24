using Xpress.Engine.Server.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Features.Operations;

/// <summary>Las operaciones que no han acabado. También van en la foto.</summary>
internal sealed class ListOperations : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/operations", HandleAsync)
        .WithName("listOperations").WithSummary("What is being done in the background or waits its turn.");

    private static async Task<Result<List<OperationView>>> HandleAsync(RunningOperations operations)
    {
        List<OperationView> open = [];
        foreach (var operation in operations.Open)
        {
            open.Add(await OperationView.OfAsync(operation));
        }

        return open;
    }
}
