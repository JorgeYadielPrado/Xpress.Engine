using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Devices;
using Xpress.Engine.Server.Shared;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>
/// Que dos dispositivos nunca tengan el mismo id. Windows se lo da al aparato que ve conectado, no a lo que hay dentro: dos memorias sin
/// número de serie en el mismo puerto, o dos tarjetas en el mismo lector, reciben el mismo. El primero que se ve se lo queda; otro volumen que
/// llegue con él lleva detrás su propio número de serie. Uno formateado es otro.
/// </summary>
internal sealed class VolumeIds(CopyFolders folders, IOptions<JsonOptions> json)
{
    /// <summary>De qué volumen es cada id: su número de serie.</summary>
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
                    all.TryAdd(device.Id, SerialOf(device)!);
                }

                return all;
            });
        }

        return [.. devices.Select(d => SerialOf(d) is { } serial && _owners.Current[d.Id] != serial ? d with { Id = $"{d.Id}#{serial}" } : d)];
    }

    private bool IsUnseen(DeviceInfo device) => SerialOf(device) is not null && !_owners.Current.ContainsKey(device.Id);

    /// <summary>Solo de los que se cambian por otro; null, su id ya es suyo.</summary>
    private static string? SerialOf(DeviceInfo device) =>
        device.Kind is DeviceKind.Memory or DeviceKind.External ? device.Identity.Values.GetValueOrDefault("VolumeSerial") : null;
}
