using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Copies;

/// <summary>Cancela un solo fichero hacia su destino. Los demás siguen.</summary>
internal sealed class CancelFile : IEndpoint
{
    /// <param name="Cancelled">No, si ya había terminado.</param>
    internal sealed record Response(bool Cancelled);

    public void Map(IEndpointRouteBuilder api) => api.MapDelete("/files/{id:long}", HandleAsync)
        .WithName("cancelFile").WithSummary("Cancels a single file to its target.");

    private static async Task<Result<Response>> HandleAsync(long id, CopyEngine engine)
    {
        return new Response(await engine.CancelFileAsync(new TransferId(id)));
    }
}
