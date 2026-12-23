using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Server.Next.Shared;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

/// <summary>Lo que se eligió para un dispositivo. Lo que no, es lo suyo de serie.</summary>
internal sealed record DeviceChoice(DeviceKind? Kind = null, string? Alias = null, bool? Visible = null, bool? CanDelete = null, bool? ReadsAhead = null);

/// <summary>Lo elegido para cada dispositivo, por su id: se recuerda al volver a conectarlo.</summary>
internal sealed class DeviceChoices
{
    private readonly string _path;
    private readonly JsonSerializerOptions _json;
    private readonly SemaphoreSlim _turn = new(1, 1);
    private Dictionary<string, DeviceChoice> _all;

    public DeviceChoices(CopyFolders folders, IOptions<JsonOptions> json)
    {
        (_path, _json) = (folders.Devices, json.Value.SerializerOptions);
        _all = new(JsonFile.Read<Dictionary<string, DeviceChoice>>(_path, _json) ?? [], StringComparer.OrdinalIgnoreCase);
    }

    public DeviceChoice Of(string id) => _all.GetValueOrDefault(id) ?? new DeviceChoice();

    public async Task ChangeAsync(string id, Func<DeviceChoice, DeviceChoice> change)
    {
        await _turn.WaitAsync();
        try
        {
            var all = new Dictionary<string, DeviceChoice>(_all, StringComparer.OrdinalIgnoreCase) { [id] = change(Of(id)) };
            if (all[id] == new DeviceChoice()) all.Remove(id);
            await JsonFile.WriteAsync(_path, all, _json);
            _all = all;
        }
        finally { _turn.Release(); }
    }
}
