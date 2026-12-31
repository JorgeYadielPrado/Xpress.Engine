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

        var (read, marker, damaged, uuid, _) = device.Marker.Look(full);
        if (!read)
        {
            throw new ReasonException(ReasonCode.MarkerUnreadable, full);
        }

        var before = marker is not null || uuid is not null ? await BeforeAsync(marker, uuid, full).ConfigureAwait(false) : Before.Nowhere;
        var markedAt = marker is null ? null : device.Marker.WrittenAt(full);
        // Sin marca, los que podrían ser él por su identidad: se prueba aquí, en el disco, cuáles tienen allí sus ficheros.
        IReadOnlyList<TargetId> evidenced = [];
        if (marker is null && !device.Data.Identity.IsEmpty)
        {
            var candidates = await kit.Inbox.AskAsync(new FindByIdentity(device.Data.Identity, damaged)).ConfigureAwait(false);
            evidenced = [.. candidates.Where(c => device.HasAny(full, c.Sample)).Select(c => c.Target)];
        }
        return await kit.Inbox.AskAsync(new RegisterTarget(device, config, marker, markedAt, before == Before.Left, damaged, uuid, evidenced, IsSame: before == Before.Same, Known: uuid is null ? device.Data.Uuid : null)).ConfigureAwait(false);
    }

    /// <summary>Qué pasa con la otra raíz en la que figura conectado el destino de una marca.</summary>
    private enum Before
    {
        /// <summary>No figura en otra.</summary>
        Nowhere,

        /// <summary>Allí ya no está: cambió de sitio antes de que se notara.</summary>
        Left,

        /// <summary>Allí sigue, y es este mismo disco por otro camino.</summary>
        Same,

        /// <summary>Allí sigue, y es otro: la marca está copiada.</summary>
        Copied,
    }

    /// <summary>Si en la otra raíz no contestan, no se sabe: se vuelve a intentar.</summary>
    private async Task<Before> BeforeAsync(Guid? session, Guid? uuid, string root)
    {
        if (await kit.Inbox.AskAsync(new WhereIs(session, uuid)).ConfigureAwait(false) is not { } before || Paths.Comparer.Equals(before, root))
        {
            return Before.Nowhere;
        }

        var (answered, seen) = await kit.TryAsync(() =>
        {
            var there = devices.At(before);
            return there.Presence.RootExists(before) ? there.Marker.Look(before) : new MarkerSeen(true, null);
        }).ConfigureAwait(false);
        if (!answered || !seen.Read)
        {
            throw new ReasonException(ReasonCode.MarkerUnreadable, before);
        }

        if (uuid is not null && seen.Uuid is not null ? seen.Uuid != uuid : seen.Session != session)
        {
            return Before.Left;
        }

        var (_, isSame) = await kit.TryAsync(() => devices.At(root).Marker.IsSame(root, before)).ConfigureAwait(false);
        return isSame ? Before.Same : Before.Copied;
    }
}
