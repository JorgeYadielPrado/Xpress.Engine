using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Devices;

/// <summary>Una persona dijo cuál es uno al que le borraron su uuid: se le vuelve a escribir, y sigue con lo que tenía a medias.</summary>
internal sealed class IdentifyDevice : IEndpoint
{
    /// <param name="Uuid">Cuál es.</param>
    /// <param name="Id">El id que tenía aquel, por si aquí aún no se conoce ese uuid.</param>
    internal sealed record Request(Guid Uuid, string? Id = null);

    public void Map(IEndpointRouteBuilder api) => api.MapPut("/devices/uuid", HandleAsync)
        .WithName("identifyDevice").WithSummary("Tells which device a connected one is: it gets its uuid and its id back, and goes on with its pending work.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict);

    private static async Task<Result> HandleAsync(string id, Request request, SeenDevices devices, VolumeIds ids, DeviceWatcher watcher, CopyEngine engine, CopyErrors errors)
    {
        var device = devices.Find(id);
        if (!device.Ok)
        {
            return device.Error;
        }

        if (device.Data.TargetIn((await engine.SnapshotAsync()).Targets) is not { IsConnected: true } target)
        {
            return errors.DeviceNotTarget;
        }

        if (request.Id is { } known)
        {
            await ids.KnowAsync(request.Uuid, known);
        }

        await engine.Target(target.Id).IdentifyAsync(request.Uuid);
        watcher.LookNow();
        return Result.Done;
    }
}
