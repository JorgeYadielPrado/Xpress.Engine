using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Targets;

/// <summary>Un destino en pausa sigue por donde iba.</summary>
internal sealed class ResumeTarget : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPost("/targets/{id:int}/resume", HandleAsync)
        .WithName("resumeTarget").WithSummary("Resumes a paused target.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result> HandleAsync(int id, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok)
        {
            return target.Error;
        }

        target.Data.Resume();
        return Result.Done;
    }
}
