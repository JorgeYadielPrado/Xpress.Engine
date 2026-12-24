using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Copies;

/// <summary>Da a unos destinos lo mismo que tiene otro, leído de los originales.</summary>
internal sealed class CloneTarget : IEndpoint
{
    internal sealed record Request(int From, IReadOnlyList<int> Targets);

    internal sealed record Response(long Id);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/copies/clone", HandleAsync)
        .WithName("cloneTarget").WithSummary("Gives some targets the same another one has.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict);

    private static async Task<Result<Response>> HandleAsync(Request request, CopyEngine engine, TargetFinder targets, RunningCopies running)
    {
        var from = await targets.FindAsync(request.From);
        if (!from.Ok)
        {
            return from.Error;
        }

        var to = await targets.FindAsync(request.Targets);
        if (!to.Ok)
        {
            return to.Error;
        }

        var copy = await engine.CloneAsync(from.Data, to.Data);
        running.Add(copy);
        return new Response(copy.Id.Value);
    }
}
