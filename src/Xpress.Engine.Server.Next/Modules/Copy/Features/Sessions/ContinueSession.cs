using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Sessions;

/// <summary>Sigue una sesión guardada, que deja de estarlo.</summary>
internal sealed class ContinueSession : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPost("/sessions/{name}/continue", HandleAsync)
        .WithName("continueSession").WithSummary("Continues a saved session.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result<SessionContinuer.Continued>> HandleAsync(string name, SessionContinuer sessions)
    {
        return await sessions.ContinueNamedAsync(name);
    }
}
