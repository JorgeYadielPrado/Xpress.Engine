using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Copy;
using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Features.Devices;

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
