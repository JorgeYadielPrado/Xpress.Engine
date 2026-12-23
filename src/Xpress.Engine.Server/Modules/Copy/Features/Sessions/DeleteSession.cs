using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Sessions;

/// <summary>Borra una sesión guardada. Lo ya copiado se queda donde está.</summary>
internal sealed class DeleteSession : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapDelete("/sessions/{name}", HandleAsync)
        .WithName("deleteSession").WithSummary("Deletes a saved session.")
        .Fails(StatusCodes.Status404NotFound);

    private static Task<Result> HandleAsync(string name, SavedSessions sessions)
    {
        return Task.FromResult<Result>(sessions.Delete(name));
    }
}
