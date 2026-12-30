using Xpress.Engine.Server.Modules.Copy.Shared.Computers;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Features.Given;

/// <summary>El otro equipo ya no puede leer eso. Lo que esté leyendo, acaba.</summary>
internal sealed class StopGiving : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapDelete("/given", HandleAsync)
        .WithName("stopGiving").WithSummary("Stops letting another computer read a path; without a name, any of them.");

    /// <param name="name">Como lo contestó la que lo dio. Sin él, todo.</param>
    private static async Task<Result> HandleAsync(string? name, GivenPaths given)
    {
        await given.RemoveAsync(name);
        return Result.Done;
    }
}
