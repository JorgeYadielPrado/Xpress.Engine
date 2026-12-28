using System.Collections.Concurrent;
using Xpress.Engine.Devices;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>Uno con alias que puede ser el que acaba de llegar sin marca.</summary>
/// <param name="Id">El que tenía.</param>
internal sealed record Lookalike(string Id, string Alias);

/// <summary>Los que llegaron sin marca y pueden ser uno con alias. Hasta que se diga cuál es o se vaya.</summary>
internal sealed class Lookalikes(DeviceChoices choices)
{
    /// <summary>Lo que puede cambiar lo que mide al formatearlo con otro sistema de ficheros: una cincuentava parte.</summary>
    private const int _formatShare = 50;

    private readonly ConcurrentDictionary<string, (string Id, IReadOnlyList<Lookalike> Others)> _maybe = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Los que puede ser; ninguno, no hay duda.</summary>
    public IReadOnlyList<Lookalike> Of(DeviceInfo info) => _maybe.TryGetValue(info.Root, out var maybe) && maybe.Id == info.Id ? maybe.Others : [];

    public void Keep(IReadOnlyList<DeviceInfo> devices)
    {
        foreach (var gone in _maybe.Where(m => !devices.Any(d => d.Id == m.Value.Id && m.Key.Equals(d.Root, StringComparison.OrdinalIgnoreCase))).ToList())
        {
            _maybe.TryRemove(gone);
        }
    }

    /// <summary>
    /// Llegó sin marca y no se sabe quién es: puede ser uno con alias al que se la borraron o que formatearon. Es de los que se cambian por otro, tiene
    /// el mismo id de Windows, mide lo mismo y aquel no está conectado. Lo tiene que decir una persona.
    /// </summary>
    /// <param name="connected">Los alias de los demás que hay conectados.</param>
    public void Doubt(DeviceInfo info, IReadOnlySet<string?> connected)
    {
        if (info.Kind is not (DeviceKind.Memory or DeviceKind.External))
        {
            return;
        }

        List<Lookalike> others = [.. choices.NamedLike(info.Id)
            .Where(c => c.Value.AliasBytes is { } bytes && Math.Abs(bytes - info.TotalBytes) <= info.TotalBytes / _formatShare && !connected.Contains(c.Value.Alias))
            .Select(c => new Lookalike(c.Key, c.Value.Alias!)).DistinctBy(o => o.Alias)];
        if (others.Count > 0)
        {
            _maybe[info.Root] = (info.Id, others);
        }
    }

    /// <summary>Ya se sabe cómo se llama. Si era uno de ellos, aquel era este: no hay que volver a preguntarlo por él.</summary>
    public async Task SettleAsync(DeviceInfo info, string? alias)
    {
        if (!_maybe.TryRemove(info.Root, out var maybe) || !maybe.Others.Any(o => o.Alias == alias))
        {
            return;
        }

        foreach (var (id, _) in choices.NamedLike(info.Id).Where(c => c.Key != info.Id && c.Value.Alias == alias))
        {
            await choices.ChangeAsync(id, c => AliasOwner.Give(c, info, null, isPending: false));
        }
    }
}
