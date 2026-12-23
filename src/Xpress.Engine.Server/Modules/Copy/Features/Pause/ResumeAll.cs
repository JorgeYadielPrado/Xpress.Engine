using Xpress.Engine.Copy;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Features.Pause;

/// <summary>Quita la pausa general: cada destino vuelve a lo que tenía.</summary>
internal sealed class ResumeAll : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPost("/resume", HandleAsync)
        .WithName("resumeAll").WithSummary("Takes the general pause off; each target goes back to what it had.");

    private static Task<Result> HandleAsync(CopyEngine engine)
    {
        engine.ResumeAll();
        return Task.FromResult(Result.Done);
    }
}
