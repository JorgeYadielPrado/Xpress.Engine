using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Sessions;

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
