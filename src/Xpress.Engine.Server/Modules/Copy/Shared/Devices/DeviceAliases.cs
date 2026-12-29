using System.Collections.Concurrent;
using Xpress.Engine.Copy;
using Xpress.Engine.Devices;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>El alias de cada dispositivo: va en su marca, y aquí queda copia por si se la borran o no se puede escribir.</summary>
internal sealed class DeviceAliases(DeviceChoices choices, Lookalikes lookalikes, CopyEngine engine)
{
    // El que dice la marca de cada destino, por su raíz y solo mientras siga ahí el mismo.
    private readonly ConcurrentDictionary<string, (string Id, string? Alias)> _marked = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>De los que ya no están se olvida lo que decía su marca.</summary>
    public void Keep(IReadOnlyList<DeviceInfo> devices)
    {
        foreach (var gone in _marked.Where(m => !devices.Any(d => d.Id == m.Value.Id && m.Key.Equals(d.Root, StringComparison.OrdinalIgnoreCase))).ToList())
        {
            _marked.TryRemove(gone);
        }
    }

    /// <summary>El que tiene; null, ninguno o no se sabe.</summary>
    public string? Of(DeviceInfo info)
    {
        if (IsMarked(info, out var its))
        {
            return its;
        }

        // De uno que no es destino nadie mira la marca.
        var chosen = choices.Of(info.Id);
        return !string.IsNullOrEmpty(chosen.Alias) && (AliasOwner.IsSure(info, chosen) || (chosen.Visible == false && AliasOwner.IsSameVolume(info, chosen))) ? chosen.Alias : null;
    }

    /// <summary>El que hay que ponerle al hacerlo destino; null, el que diga su marca. Vacío, ninguno.</summary>
    /// <param name="mark">La que trae: manda ella, salvo que haya otro sin escribir. Sin marca, solo el que es suyo con certeza.</param>
    public string? For(DeviceInfo info, Guid? mark)
    {
        var chosen = choices.Of(info.Id);
        return mark is not null ? chosen.IsAliasPending && chosen.AliasMark == mark ? chosen.Alias : null
            : IsMarked(info, out var its) ? its
            : AliasOwner.IsSure(info, chosen) ? chosen.Alias : null;
    }

    /// <summary>El que tiene ahora como destino.</summary>
    public void Marked(DeviceInfo info, string? alias) => _marked[info.Root] = (info.Id, alias);

    /// <summary>La sesión que dice su marca; null, no lleva o no se puede leer.</summary>
    public async Task<Guid?> MarkOfAsync(Device device) => device.IsFolder ? (await engine.Notes.ReadAsync(device.Info.Root))?.Session : null;

    /// <summary>Le pone un alias; null, se lo quita. Manda sobre su marca hasta que esté escrito en ella (<see cref="SettleAsync"/>).</summary>
    public async Task NameAsync(Device device, string? alias)
    {
        var info = device.Info;
        var mark = await MarkOfAsync(device);
        Marked(info, alias);
        await choices.ChangeAsync(info.Id, c => AliasOwner.Give(c, info, alias ?? "", isPending: true) with { AliasMark = mark });
        await lookalikes.SettleAsync(info, alias);
    }

    /// <summary>Copia aquí el alias que ya está en la marca de cada uno. De los que no son destino nadie la mira: el suyo es el de aquí.</summary>
    public async Task SettleAsync(IReadOnlyList<Device> devices)
    {
        var targets = (await engine.SnapshotAsync()).Targets;
        foreach (var device in devices.Where(d => d.IsFolder && d.Visible))
        {
            if (device.TargetIn(targets) is not { IsConnected: true, CarriesAlias: true } target)
            {
                continue;
            }

            // Se le puso mientras se hacía destino: aún no lo sabe.
            var chosen = choices.Of(device.Info.Id);
            if (chosen.IsAliasPending && chosen.Alias != (target.Alias ?? "") && chosen.AliasMark is { } mark && await MarkOfAsync(device) == mark)
            {
                var alias = chosen.Alias is "" ? null : chosen.Alias;
                var its = engine.Target(target.Id);
                its.SetAlias(alias);
                its.SetLabels(DeviceLabels.Of(device with { Alias = alias }));
                Marked(device.Info, alias);
                continue;
            }

            Marked(device.Info, target.Alias);
            if (Settled(choices.Of(device.Info.Id)) != choices.Of(device.Info.Id))
            {
                await choices.ChangeAsync(device.Info.Id, Settled);
            }

            // Si mientras tanto se le puso otro, ese sigue pendiente.
            DeviceChoice Settled(DeviceChoice now) =>
                now.IsAliasPending && now.Alias != (target.Alias ?? "") ? now : AliasOwner.Give(now, device.Info, target.Alias, isPending: false);
        }
    }

    /// <summary>Se sabe cómo se llama desde que está conectado, aunque sea de ninguna forma.</summary>
    private bool IsMarked(DeviceInfo info, out string? alias)
    {
        var isKnown = _marked.TryGetValue(info.Root, out var its) && its.Id == info.Id;
        alias = isKnown ? its.Alias : null;
        return isKnown;
    }
}
