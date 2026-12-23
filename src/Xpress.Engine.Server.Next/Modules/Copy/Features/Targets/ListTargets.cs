using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Targets;

/// <summary>Los destinos que se enseñan, y cómo va cada uno.</summary>
internal sealed class ListTargets : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/targets", HandleAsync)
        .WithName("listTargets").WithSummary("The targets and how each one is going.");

    private static async Task<Result<List<TargetView>>> HandleAsync(CopyEngine engine, ShownTargets shown) =>
        shown.In(await engine.SnapshotAsync()).Select(TargetView.Of).ToList();
}
