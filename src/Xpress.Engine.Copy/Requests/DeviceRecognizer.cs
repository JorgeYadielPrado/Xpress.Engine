using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Targets;

namespace Xpress.Engine.Copy;

/// <summary>
/// Da de alta un aparato: mira en él lo que hace falta para saber si es uno que vuelve (su marca, sus ficheros) y lo pide al
/// coordinador, que decide (<see cref="TargetDoor"/>). Una memoria que se fue y vuelve nunca entra como otra: si no se puede
/// saber, no se da de alta y se vuelve a intentar.
/// </summary>
internal sealed class DeviceRecognizer(ProbeKit kit, DeviceCatalog devices, int sharedChunk)
{
    public Task<TargetId> AddAsync(string root, TargetConfig config, DeviceData data)
    {
        var full = devices.Existing(root);
        return AddAsync(devices.Make(full, data), full, config);
    }

    /// <summary>Uno al que se le habla con un driver.</summary>
    public Task<TargetId> AddAsync(ITargetDriver driver, TargetConfig config, DeviceData data)
    {
        var device = devices.Add(driver, data);
        return AddAsync(device, devices.Existing(device.Root), config);
    }

    private async Task<TargetId> AddAsync(IDevice device, string full, TargetConfig config)
    {
        config = config.On(device);
        if (config.Refuses(device, config.WriteMode, sharedChunk) is { } why)
        {
            throw Texts.Error(m => new ArgumentException(m), why);
        }

        var (read, marker, damaged) = device.Marker.Look(full);
        if (!read)
        {
            throw new ReasonException(ReasonCode.MarkerUnreadable, full);
        }

        var moved = marker is { } session && await HasMovedAsync(session, full).ConfigureAwait(false);
        var markedAt = marker is null ? null : device.Marker.WrittenAt(full);
        // Sin marca, los que podrían ser él por su identidad: se prueba aquí, en el disco, cuáles tienen allí sus ficheros.
        IReadOnlyList<TargetId> evidenced = [];
        if (marker is null && !device.Data.Identity.IsEmpty)
        {
            var candidates = await kit.Inbox.AskAsync(new FindByIdentity(device.Data.Identity, damaged)).ConfigureAwait(false);
            evidenced = [.. candidates.Where(c => device.HasAny(full, c.Sample)).Select(c => c.Target)];
        }
        return await kit.Inbox.AskAsync(new RegisterTarget(device, config, marker, markedAt, moved, damaged, evidenced)).ConfigureAwait(false);
    }

    /// <summary>
    /// La sesión de esa marca figura conectada en otra raíz: si allí ya no está, es que cambió de sitio antes de que se notara.
    /// Si sigue, este es otro con la marca copiada. Si allí no contestan, no se sabe: se vuelve a intentar.
    /// </summary>
    private async Task<bool> HasMovedAsync(Guid session, string root)
    {
        if (await kit.Inbox.AskAsync(new WhereIsSession(session)).ConfigureAwait(false) is not { } before || Paths.Comparer.Equals(before, root))
        {
            return false;
        }

        var (answered, seen) = await kit.TryAsync(() =>
        {
            var there = devices.At(before);
            return there.Presence.RootExists(before) ? there.Marker.Look(before) : new MarkerSeen(true, null);
        }).ConfigureAwait(false);
        return answered && seen.Read ? seen.Session != session : throw new ReasonException(ReasonCode.MarkerUnreadable, before);
    }
}
