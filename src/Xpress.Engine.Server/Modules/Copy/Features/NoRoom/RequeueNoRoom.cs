using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.NoRoom;

/// <summary>Vuelve a intentar lo que no cupo; lo que siga sin caber vuelve a la lista.</summary>
internal sealed class RequeueNoRoom : IEndpoint
{
    /// <param name="Ids">Solo estos; sin ellos, todos.</param>
    internal sealed record Request(IReadOnlyList<long>? Ids = null);

    /// <param name="Copy">La copia nueva; no viene si no había nada.</param>
    internal sealed record Response(long? Copy);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/targets/{id:int}/no-room/requeue", HandleAsync)
        .WithName("requeueNoRoom").WithSummary("Tries again what did not fit.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static async Task<Result<Response>> HandleAsync(int id, Request request, RunningCopies running, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok)
        {
            return target.Error;
        }

        var copy = await target.Data.NoRoom.RequeueAsync(request.Ids?.Select(i => new TransferId(i)));
        if (copy is not null)
        {
            running.Add(copy);
        }

        return new Response(copy?.Id.Value);
    }
}
