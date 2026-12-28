using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Server.Shared;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>Lo que se eligió para un dispositivo. Lo que no, es lo suyo de serie.</summary>
/// <param name="Alias">Copia del que va en su marca, por si se la borran. Vacío, se le quitó y aún no se ha escrito.</param>
/// <param name="AliasVolume">De qué volumen es el alias: el id no basta, que Windows da a veces el mismo a dos memorias.</param>
/// <param name="AliasDisk">De qué aparato es: su número de serie, que no cambia al formatearlo.</param>
/// <param name="AliasBytes">Lo que mide: formateada, es lo único que sigue diciendo de una memoria.</param>
/// <param name="AliasMark">La sesión de la marca que tenía al ponérselo: sin escribir, el alias solo manda sobre esa marca.</param>
/// <param name="IsAliasPending">Aún no está en su marca: no se pudo escribir, no cabe o no es destino.</param>
internal sealed record DeviceChoice(DeviceKind? Kind = null, string? Alias = null, string? AliasVolume = null, string? AliasDisk = null, long? AliasBytes = null, Guid? AliasMark = null, bool IsAliasPending = false, bool? Visible = null, bool? CanDelete = null, bool? CanMove = null, bool? ReadsAhead = null);

/// <summary>Lo elegido para cada dispositivo, por su id: se recuerda al volver a conectarlo.</summary>
internal sealed class DeviceChoices(CopyFolders folders, IOptions<JsonOptions> json)
{
    private readonly JsonStore<Dictionary<string, DeviceChoice>> _all = new(folders.Devices, json.Value.SerializerOptions, saved => new(saved ?? [], StringComparer.OrdinalIgnoreCase));

    public DeviceChoice Of(string id) => _all.Current.GetValueOrDefault(id) ?? new DeviceChoice();

    /// <summary>Los que se llaman de alguna forma y tienen el mismo id de Windows, sin contar lo que se le añade para distinguirlos.</summary>
    public IReadOnlyList<KeyValuePair<string, DeviceChoice>> NamedLike(string id) =>
        [.. _all.Current.Where(c => !string.IsNullOrEmpty(c.Value.Alias) && VolumeIds.OfWindows(c.Key).Equals(VolumeIds.OfWindows(id), StringComparison.OrdinalIgnoreCase))];

    public Task ChangeAsync(string id, Func<DeviceChoice, DeviceChoice> change) => _all.ChangeAsync(now =>
    {
        var all = new Dictionary<string, DeviceChoice>(now, StringComparer.OrdinalIgnoreCase) { [id] = change(now.GetValueOrDefault(id) ?? new DeviceChoice()) };
        if (all[id] == new DeviceChoice())
        {
            all.Remove(id);
        }

        return all;
    });
}
