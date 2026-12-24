using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Sessions;

/// <summary>Sigue una sesión guardada, que deja de estarlo.</summary>
internal sealed class ContinueSession : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPost("/sessions/{name}/continue", HandleAsync)
        .WithName("continueSession").WithSummary("Continues a saved session.")
        .Fails(StatusCodes.Status404NotFound, StatusCodes.Status409Conflict);

    private static async Task<Result<SessionContinuer.Continued>> HandleAsync(string name, SessionContinuer sessions)
    {
        return await sessions.ContinueNamedAsync(name);
    }
}
