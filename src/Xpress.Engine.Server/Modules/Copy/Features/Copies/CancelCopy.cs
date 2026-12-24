using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Copies;

/// <summary>
/// Cancela lo que le queda a una copia en todos sus destinos. Contesta cuando es real: ya no se escribe nada de ella.
/// </summary>
internal sealed class CancelCopy : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapDelete("/copies/{id:long}", HandleAsync)
        .WithName("cancelCopy").WithSummary("Cancels a copy; answers when nothing of it is being written.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result> HandleAsync(long id, RunningCopies running, CancellationToken cancel)
    {
        var copy = running.Find(id);
        if (!copy.Ok)
        {
            return copy.Error;
        }

        copy.Data.Cancel();
        await copy.Data.Completion.WaitAsync(cancel);
        return Result.Done;
    }
}
