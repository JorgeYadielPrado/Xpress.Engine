using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Devices;
using Xpress.Engine.Server.Shared;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>
/// Que dos dispositivos nunca tengan el mismo id. Windows se lo da al aparato que ve conectado, no a lo que hay dentro: dos memorias sin
/// número de serie en el mismo puerto, o dos tarjetas en el mismo lector, reciben el mismo. El primero que se ve se lo queda; otro que
/// llegue con él lleva detrás su propio número de serie. Una memoria formateada es otra; un disco sigue siendo él, que el suyo no cambia.
/// </summary>
internal sealed class VolumeIds(CopyFolders folders, IOptions<JsonOptions> json)
{
    private const char _mark = '#';

    /// <summary>De quién es cada id: su número de serie.</summary>
    private readonly JsonStore<Dictionary<string, string>> _owners = new(folders.Volumes, json.Value.SerializerOptions, saved => new(saved ?? [], StringComparer.OrdinalIgnoreCase));

    public async Task<IReadOnlyList<DeviceInfo>> GiveAsync(IReadOnlyList<DeviceInfo> devices)
    {
        if (devices.Any(IsUnseen))
        {
            await _owners.ChangeAsync(now =>
            {
                var all = new Dictionary<string, string>(now, StringComparer.OrdinalIgnoreCase);
                foreach (var device in devices.Where(IsUnseen))
                {
                    all[device.Id] = SerialOf(device)!;
                }

                return all;
            });
        }

        return [.. devices.Select(d => SerialOf(d) is { } serial && _owners.Current[d.Id] != serial ? d with { Id = $"{d.Id}{_mark}{serial}" } : d)];
    }

    /// <summary>El que le da el sistema, que pueden compartir varios.</summary>
    public static string OfWindows(string id) => id.Split(_mark)[0];

    /// <summary>Nadie lo tiene, o es de este disco y se apuntó por su volumen.</summary>
    private bool IsUnseen(DeviceInfo device) =>
        SerialOf(device) is { } serial && (!_owners.Current.TryGetValue(device.Id, out var owner) || (owner != serial && owner == VolumeOf(device)));

    /// <summary>Solo de los que se cambian por otro; null, su id ya es suyo.</summary>
    private static string? SerialOf(DeviceInfo device) => device.Kind switch
    {
        DeviceKind.Memory => device.Identity.Values.GetValueOrDefault("VolumeSerial"),
        DeviceKind.External => DiskOf(device) ?? device.Identity.Values.GetValueOrDefault("VolumeSerial"),
        _ => null,
    };

    /// <summary>El número de serie del volumen: cambia al formatearlo. Null, no se sabe.</summary>
    public static string? VolumeOf(DeviceInfo device) =>
        device.Identity.Values.GetValueOrDefault("VolumeSerial") ?? device.Identity.Values.GetValueOrDefault("VolumeUUID");

    /// <summary>El número de serie del aparato: no cambia. Null, no lo dice.</summary>
    public static string? DiskOf(DeviceInfo device) => device.Identity.Values.GetValueOrDefault("DiskSerial");
}
