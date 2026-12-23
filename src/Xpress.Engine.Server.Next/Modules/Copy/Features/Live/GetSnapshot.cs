using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Live;

/// <summary>La foto una vez, para quien no quiera el canal.</summary>
internal sealed class GetSnapshot : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/snapshot", HandleAsync)
        .WithName("getSnapshot").WithSummary("How everything is right now.");

    private static async Task<Result<SnapshotView>> HandleAsync(CopyEngine engine, SeenDevices devices) => await SnapshotView.TakeAsync(engine, devices);
}
