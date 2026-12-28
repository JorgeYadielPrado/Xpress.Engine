using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Server.Shared;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>Lo que se eligió para un dispositivo. Lo que no, es lo suyo de serie.</summary>
/// <param name="Alias">Copia del que va en su marca, por si se la borran.</param>
/// <param name="AliasOf">El número de serie del volumen que lo tiene: Windows da a veces el mismo id a dos memorias, y un alias nunca es de otra.</param>
internal sealed record DeviceChoice(DeviceKind? Kind = null, string? Alias = null, string? AliasOf = null, bool? Visible = null, bool? CanDelete = null, bool? CanMove = null, bool? ReadsAhead = null);

/// <summary>Lo elegido para cada dispositivo, por su id: se recuerda al volver a conectarlo.</summary>
internal sealed class DeviceChoices(CopyFolders folders, IOptions<JsonOptions> json)
{
    private readonly JsonStore<Dictionary<string, DeviceChoice>> _all = new(folders.Devices, json.Value.SerializerOptions, saved => new(saved ?? [], StringComparer.OrdinalIgnoreCase));

    public DeviceChoice Of(string id) => _all.Current.GetValueOrDefault(id) ?? new DeviceChoice();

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
