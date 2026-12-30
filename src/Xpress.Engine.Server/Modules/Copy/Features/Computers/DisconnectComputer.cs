using Xpress.Engine.Server.Modules.Copy.Shared.Computers;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Features.Computers;

/// <summary>Ya no se copia más de ese equipo: lo que quedaba suyo falla, sin esperarlo.</summary>
internal sealed class DisconnectComputer : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapDelete("/computers/{id}", HandleAsync)
        .WithName("disconnectComputer").WithSummary("Nothing else is copied from that computer; what was left fails.");

    private static Task<Result> HandleAsync(string id, ComputerSources computers)
    {
        computers.Disconnect(id);
        return Task.FromResult(Result.Done);
    }
}
