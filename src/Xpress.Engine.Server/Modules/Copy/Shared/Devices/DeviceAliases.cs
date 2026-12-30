using System.Collections.Concurrent;
using Xpress.Engine.Devices;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>
/// El alias de cada dispositivo, mientras el motor está en marcha: lo recuerda quien lo usa, por el <c>uuid</c> del dispositivo, y se lo dice
/// cuando aparece. No se escribe en él: cada negocio lo llama como quiere.
/// </summary>
internal sealed class DeviceAliases(DeviceChoices choices, DeviceTags tags)
{
    private readonly ConcurrentDictionary<string, (Guid? Uuid, string? Volume, string? Alias)> _given = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>El que tiene; null, ninguno o aún no se ha dicho.</summary>
    public string? Of(DeviceInfo info) => _given.TryGetValue(info.Id, out var its) && its.Uuid == tags.UuidOf(info, out _) ? its.Alias : KeptOf(info);

    /// <summary>Se llama así; null, se le quita.</summary>
    public async Task NameAsync(DeviceInfo info, string? alias)
    {
        _given[info.Id] = (tags.UuidOf(info, out _), VolumeIds.VolumeOf(info), alias);
        if (choices.Of(info.Id).Alias is not null)
        {
            await choices.ChangeAsync(info.Id, AliasOwner.Forget);
        }
    }

    /// <summary>
    /// A uno recién conectado se le puede poner nombre antes de que se le escriba su uuid: en cuanto lo lleva, es de ese uuid. Si se quita
    /// antes, se olvida: sin él no se sabe si el que vuelve es el mismo.
    /// </summary>
    public void Settle(IReadOnlyList<DeviceInfo> devices)
    {
        foreach (var (id, its) in _given.Where(g => g.Value.Uuid is null))
        {
            if (devices.FirstOrDefault(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase) && VolumeIds.VolumeOf(d) == its.Volume) is not { } info)
            {
                _given.TryRemove(new(id, its));
            }
            else if (tags.UuidOf(info, out _) is { } uuid)
            {
                _given.TryUpdate(id, its with { Uuid = uuid }, its);
            }
        }
    }

    /// <summary>El que guardaba aquí la versión de antes, si es suyo con certeza: hasta que lo recuerde quien lo usa.</summary>
    private string? KeptOf(DeviceInfo info)
    {
        var kept = choices.Of(info.Id);
        return !string.IsNullOrEmpty(kept.Alias)
            && (AliasOwner.IsSure(info, kept) || (AliasOwner.IsSameVolume(info, kept) && (kept.IsAliasPending || kept.Visible == false || tags.OldAliasOf(info) == kept.Alias))) ? kept.Alias : null;
    }
}
