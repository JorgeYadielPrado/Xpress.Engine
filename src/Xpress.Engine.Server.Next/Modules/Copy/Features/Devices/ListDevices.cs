using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using Xpress.Engine.Copy.Next;
using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Devices;

/// <summary>Los dispositivos conectados.</summary>
internal sealed class ListDevices : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/devices", HandleAsync)
        .WithName("listDevices").WithSummary("The connected devices.");

    private static async Task<Result<List<DeviceView>>> HandleAsync(SeenDevices devices, CopyEngine engine, FileExplorer explorer)
    {
        var targets = (await engine.SnapshotAsync()).Targets;
        return devices.Now.Select(d => DeviceView.Of(d, targets, explorer)).ToList();
    }
}
