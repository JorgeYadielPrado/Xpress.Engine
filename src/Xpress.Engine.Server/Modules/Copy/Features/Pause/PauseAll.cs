using Xpress.Engine.Copy;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Features.Pause;

/// <summary>La pausa general: todo se para en el acto.</summary>
internal sealed class PauseAll : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPost("/pause", HandleAsync)
        .WithName("pauseAll").WithSummary("Pauses everything.");

    private static Task<Result> HandleAsync(CopyEngine engine)
    {
        engine.PauseAll();
        return Task.FromResult(Result.Done);
    }
}
