using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Devices;
using Xpress.Engine.Server.Shared;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>
/// Que dos dispositivos nunca tengan el mismo id. Windows se lo da al aparato que ve conectado, no a lo que hay dentro: dos memorias sin
/// número de serie en el mismo puerto, o dos tarjetas en el mismo lector, reciben el mismo. El primero que se ve se lo queda; otro que
/// llegue con él lleva detrás su propio número de serie. El que lleva su uuid conserva siempre
/// el id con que se le conoció, en cualquier puerto. Una memoria formateada es otra; un disco sigue siendo él, que el suyo no cambia.
/// </summary>
internal sealed class VolumeIds(CopyFolders folders, IOptions<JsonOptions> json, DeviceTags tags)
{
    private const char _mark = '#';

    /// <summary>De quién es cada id: su número de serie.</summary>
    private readonly JsonStore<Dictionary<string, string>> _owners = new(folders.Volumes, json.Value.SerializerOptions, saved => new(saved ?? [], StringComparer.OrdinalIgnoreCase));

    /// <summary>El id de cada uuid.</summary>
    private readonly JsonStore<Dictionary<Guid, string>> _known = new(folders.Uuids, json.Value.SerializerOptions, saved => saved ?? []);

    public async Task<IReadOnlyList<DeviceInfo>> GiveAsync(IReadOnlyList<DeviceInfo> devices)
    {
        await tags.LookAsync(devices);
        var given = new List<DeviceInfo>();
        foreach (var device in await BySerialAsync(devices))
        {
            given.Add(await ByUuidAsync(device, given));
        }

        return given;
    }

    /// <summary>
    /// Cuál es uno que no lo lleva escrito: se lo borraron, o es un disco que formatearon. Solo con sus dos números de serie, o el del disco. Null, no
    /// se sabe con certeza.
    /// </summary>
    public Guid? UuidFor(DeviceInfo device) =>
        DiskOf(device) is not null && SerialOf(device) is { } serial && _owners.Current.GetValueOrDefault(device.Id) == serial
            ? _known.Current.Where(k => k.Value.Equals(device.Id, StringComparison.OrdinalIgnoreCase)).Select(k => (Guid?)k.Key).LastOrDefault() : null;

    /// <summary>Alguien dijo cuál es: ese uuid tiene ese id, si no lo tiene ya otro.</summary>
    public async Task KnowAsync(Guid uuid, string id)
    {
        if (!_known.Current.ContainsKey(uuid) && !_known.Current.ContainsValue(id))
        {
            await _known.ChangeAsync(now => new Dictionary<Guid, string>(now) { [uuid] = id });
        }
    }

    /// <summary>El de su uuid. Si es la primera vez que se ve, el que traiga, salvo que ya sea de otro.</summary>
    private async Task<DeviceInfo> ByUuidAsync(DeviceInfo device, List<DeviceInfo> before)
    {
        if (SerialOf(device) is not { } serial || tags.UuidOf(device, out var isCertain) is not { } uuid)
        {
            return device;
        }

        if (_known.Current.TryGetValue(uuid, out var id))
        {
            // Otro número de serie sin que el motor diga que es él: le copiaron los ficheros de aquel.
            var isOther = _owners.Current.TryGetValue(id, out var owner) && owner != serial && !isCertain;
            if (isOther || before.Exists(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
            {
                return device;
            }
        }
        else
        {
            // Un disco formateado sigue siendo él: su número de serie no cambia.
            var isFormatted = device.Kind == DeviceKind.External && DiskOf(device) is not null;
            id = !isFormatted && _known.Current.ContainsValue(device.Id) ? $"{device.Id}{_mark}{uuid.ToString("N")[..8]}" : device.Id;
            await _known.ChangeAsync(now => new Dictionary<Guid, string>(now) { [uuid] = id });
        }

        if (_owners.Current.GetValueOrDefault(id) != serial)
        {
            await _owners.ChangeAsync(now => new Dictionary<string, string>(now, StringComparer.OrdinalIgnoreCase) { [id] = serial });
        }

        return device with { Id = id };
    }

    private async Task<IReadOnlyList<DeviceInfo>> BySerialAsync(IReadOnlyList<DeviceInfo> devices)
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
