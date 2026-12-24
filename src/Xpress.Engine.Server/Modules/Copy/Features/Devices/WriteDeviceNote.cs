using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Devices;

/// <summary>Deja un texto escrito en un dispositivo, junto a su marca. El motor no lo mira.</summary>
internal sealed class WriteDeviceNote : IEndpoint
{
    /// <param name="Note">Lo que se deja, en lugar de lo que hubiera. Vacío, se quita.</param>
    internal sealed record Request(string Note);

    public void Map(IEndpointRouteBuilder api) => api.MapPut("/devices/note", HandleAsync)
        .WithName("writeDeviceNote").WithSummary("Leaves a text written on a target device: now if it was copied to before, or with its first file. Phones do not keep it.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict);

    private static async Task<Result> HandleAsync(string id, Request request, SeenDevices devices, CopyEngine engine, CopyErrors errors)
    {
        var device = devices.Find(id);
        if (!device.Ok)
        {
            return device.Error;
        }

        if (request.Note.Length > DeviceNote.Longest)
        {
            return errors.NoteTooLong(DeviceNote.Longest);
        }

        var target = (await engine.SnapshotAsync()).Targets.FirstOrDefault(t => t.IsConnected && device.Data.Holds(t.Root));
        if (target is null)
        {
            return errors.DeviceNotTarget;
        }

        engine.Notes.Write(engine.Target(target.Id), request.Note);
        return Result.Done;
    }
}
