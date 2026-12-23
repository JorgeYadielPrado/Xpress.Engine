using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Drops;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Copies;

/// <summary>Tira rutas a unos destinos. Vuelve al momento: la copia sigue sola.</summary>
internal sealed class StartCopy : IEndpoint
{
    internal sealed record Response(long Id);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/copies", HandleAsync)
        .WithName("startCopy").WithSummary("Copies or moves paths to some targets.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static async Task<Result<Response>> HandleAsync(CopyRequest request, CopyEngine engine, TargetFinder targets, RunningCopies running, DropRules rules)
    {
        var to = await targets.FindAsync(request.Targets);
        if (!to.Ok) return to.Error;
        var copy = engine.Copy(request.Paths, to.Data, await rules.OptionsAsync(request));
        running.Add(copy);
        return new Response(copy.Id.Value);
    }
}
