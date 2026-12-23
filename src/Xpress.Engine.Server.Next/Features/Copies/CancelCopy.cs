using Microsoft.AspNetCore.Http.HttpResults;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Features.Copies;

/// <summary>
/// Cancela lo que le queda a una copia en todos sus destinos. Contesta cuando es real: ya no se escribe nada de ella.
/// </summary>
internal static class CancelCopy
{
    public static void Map(RouteGroupBuilder copies) => copies.MapDelete("/{id:long}", HandleAsync)
        .WithName("cancelCopy").WithSummary("Cancels a copy; answers when nothing of it is being written.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<NoContent> HandleAsync(long id, RunningCopies running, CancellationToken cancel)
    {
        var copy = running.Find(id);
        copy.Cancel();
        await copy.Completion.WaitAsync(cancel);
        return TypedResults.NoContent();
    }
}
