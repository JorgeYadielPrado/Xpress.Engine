using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Devices;

/// <summary>Lo que un programa dejó escrito en un dispositivo la última vez que se le copió, aquí o en otro equipo.</summary>
internal sealed class ReadDeviceNote : IEndpoint
{
    /// <param name="Session">La sesión que dice su marca; null, si no tiene o no se deja leer.</param>
    /// <param name="At">Cuándo empezó.</param>
    /// <param name="Note">El texto, tal como se dejó. Cualquiera con el dispositivo puede cambiarlo.</param>
    internal sealed record Response(Guid? Session, DateTimeOffset? At, string? Note);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/devices/note", HandleAsync)
        .WithName("readDeviceNote").WithSummary("The text a program left written on a device, here or on another computer.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result<Response>> HandleAsync(string id, SeenDevices devices, CopyEngine engine)
    {
        var device = devices.Find(id);
        if (!device.Ok)
        {
            return device.Error;
        }

        var note = await engine.Notes.ReadAsync(device.Data.Info.Root);
        return new Response(note?.Session, note?.At, note?.Text);
    }
}
