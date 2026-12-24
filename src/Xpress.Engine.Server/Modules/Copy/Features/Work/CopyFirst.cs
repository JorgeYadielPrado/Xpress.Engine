using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Work;

/// <summary>Copia primero unos ficheros que esperan, en el orden dado.</summary>
internal sealed class CopyFirst : IEndpoint
{
    internal sealed record Request(IReadOnlyList<long> Ids);

    /// <param name="Moved">Cuántos se adelantaron: los que ya empezaron, no.</param>
    internal sealed record Response(int Moved);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/targets/{id:int}/work/first", HandleAsync)
        .WithName("copyFirst").WithSummary("Copies some waiting files first, in the given order.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static async Task<Result<Response>> HandleAsync(int id, Request request, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok)
        {
            return target.Error;
        }

        var moved = 0;
        foreach (var file in request.Ids)
        {
            if (await target.Data.CopyFirstAsync(new TransferId(file)))
            {
                moved++;
            }
        }

        return new Response(moved);
    }
}
