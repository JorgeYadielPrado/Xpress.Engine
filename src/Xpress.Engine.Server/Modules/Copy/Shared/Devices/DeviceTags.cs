using System.Collections.Concurrent;
using Xpress.Engine.Copy;
using Xpress.Engine.Devices;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>Lo que lleva escrito cada dispositivo. Se lee una vez, al aparecer; de los que son destino, lo sabe el motor.</summary>
internal sealed class DeviceTags(CopyEngine engine)
{
    private readonly ConcurrentDictionary<string, (string? Volume, MarkerSeen Seen)> _all = new(StringComparer.OrdinalIgnoreCase);
    private volatile IReadOnlyList<TargetSnapshot> _targets = [];

    /// <summary>
    /// Mira los que acaban de aparecer, y los que son destino y aún no llevan lo que el motor les escribió. Olvida los que ya no están. El que no se deja
    /// leer, a la vuelta siguiente.
    /// </summary>
    public async Task LookAsync(IReadOnlyList<DeviceInfo> devices)
    {
        foreach (var gone in _all.Where(t => !devices.Any(d => Is(d, t.Key, t.Value.Volume))).ToList())
        {
            _all.TryRemove(gone);
        }

        _targets = [.. (await engine.SnapshotAsync()).Targets.Where(t => t.IsConnected)];
        await Task.WhenAll(devices.Where(d => !DevicePath.IsAddress(d.Root) && IsUnseen(d)).Select(async device =>
        {
            var seen = await engine.Notes.LookAsync(device.Root);
            if (seen.Read)
            {
                _all[device.Root] = (VolumeIds.VolumeOf(device), seen);
            }
        }));
    }

    /// <summary>Qué aparato es. Null, no lo lleva escrito o no se sabe todavía.</summary>
    /// <param name="isCertain">Lo dice también el motor: es suyo, y no de otro del que copiaron los ficheros.</param>
    public Guid? UuidOf(DeviceInfo device, out bool isCertain)
    {
        var uuid = Of(device).Uuid;
        isCertain = uuid is not null && uuid == TargetAt(device)?.Uuid;
        return uuid;
    }

    private bool IsUnseen(DeviceInfo device) => !_all.TryGetValue(device.Root, out var tag) || (TargetAt(device)?.Uuid is { } uuid && uuid != tag.Seen.Uuid);

    private TargetSnapshot? TargetAt(DeviceInfo device) => _targets.FirstOrDefault(t => t.Root.Equals(device.Root, StringComparison.OrdinalIgnoreCase));

    /// <summary>El nombre que le dejaron escrito las versiones de antes.</summary>
    public string? OldAliasOf(DeviceInfo device) => Of(device).OldAlias;

    private MarkerSeen Of(DeviceInfo device) => _all.TryGetValue(device.Root, out var tag) && Is(device, device.Root, tag.Volume) ? tag.Seen : default;

    private static bool Is(DeviceInfo device, string root, string? volume) => device.Root.Equals(root, StringComparison.OrdinalIgnoreCase) && VolumeIds.VolumeOf(device) == volume;
}
