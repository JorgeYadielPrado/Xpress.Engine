using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Targets;

/// <summary>Los destinos que hay, y cómo va cada uno.</summary>
internal sealed class ListTargets : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/targets", HandleAsync)
        .WithName("listTargets").WithSummary("The targets and how each one is going.");

    private static async Task<Result<List<TargetView>>> HandleAsync(CopyEngine engine) =>
        (await engine.SnapshotAsync()).Targets.Select(TargetView.Of).ToList();
}
