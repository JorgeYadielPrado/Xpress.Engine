using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Sessions;

/// <summary>Olvida lo que quedó sin terminar la vez anterior. Lo ya copiado se queda donde está.</summary>
internal sealed class DiscardUnfinished : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapDelete("/unfinished", HandleAsync)
        .WithName("discardUnfinished").WithSummary("Forgets what was left unfinished last time.");

    private static Task<Result> HandleAsync(SavedSessions sessions)
    {
        sessions.Forget();
        return Task.FromResult<Result>(Result.Done);
    }
}
