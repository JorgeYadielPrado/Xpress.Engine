using System.Collections.Concurrent;
using Xpress.Engine.Copy;
using Xpress.Engine.Devices;
using Xpress.Engine.Server.Shared;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>Los dispositivos que hay. Se miran en un solo sitio, cada poco; preguntar aquí no toca ninguno.</summary>
internal sealed class SeenDevices(DeviceChoices choices, DeviceNames names, CopyEngine engine, CopyErrors errors)
{
    private readonly ConcurrentDictionary<string, Exception> _problems = new(StringComparer.OrdinalIgnoreCase);
    // El que dice la marca de cada destino, por su raíz y solo mientras siga ahí el mismo.
    private readonly ConcurrentDictionary<string, (string Id, string? Alias)> _aliases = new(StringComparer.OrdinalIgnoreCase);
    private volatile IReadOnlyList<DeviceInfo> _found = [];

    public IReadOnlyList<Device> Now => [.. _found.Select(Of)];

    public Result<Device> Find(string id) => _found.FirstOrDefault(d => d.Id == id) is { } info ? Of(info) : errors.DeviceNotFound;

    /// <summary>Qué es el dispositivo en el que está esa ruta; null, si no está en ninguno.</summary>
    public DeviceKind? KindAt(string path) => At(path)?.Kind;

    /// <summary>Por qué no se puede borrar algo de ahí; null, se puede.</summary>
    public Error? RefusesDelete(IEnumerable<string> paths) => paths.Any(p => At(p) is { CanDelete: false }) ? errors.DeleteNotAllowed : null;

    /// <summary>Por qué no se puede mover algo que está ahí; null, se puede. Mover borra el original: donde no se borra, tampoco se mueve.</summary>
    public Error? RefusesMove(IReadOnlyCollection<string> paths) => RefusesDelete(paths) ?? (paths.Any(p => At(p) is { CanMove: false }) ? errors.MoveNotAllowed : null);

    /// <summary>El dispositivo en el que está esa ruta; null, en ninguno conocido.</summary>
    public Device? At(string path) => Now.Where(d => d.Holds(path)).MaxBy(d => d.Info.Root.Length);

    /// <summary>Lo que se copia de ahí está. A un celular no se le pregunta por cada cosa, que puede estar copiando: basta con que esté él.</summary>
    public bool IsThere(string path) => DevicePath.IsAddress(path) ? At(path) is not null : Path.Exists(path);

    /// <summary>Los que hay ahora. De uno que ya no está se olvida lo que le pasaba.</summary>
    public void Found(IReadOnlyList<DeviceInfo> devices)
    {
        _found = devices;
        foreach (var gone in _problems.Keys.Except(devices.Select(d => d.Root), StringComparer.OrdinalIgnoreCase))
        {
            _problems.TryRemove(gone, out _);
        }

        foreach (var gone in _aliases.Where(a => !devices.Any(d => d.Id == a.Value.Id && a.Key.Equals(d.Root, StringComparison.OrdinalIgnoreCase))).ToList())
        {
            _aliases.TryRemove(gone);
        }
    }

    /// <summary>El alias que tiene en su marca. Se guarda además aquí, para devolvérselo si se la borran.</summary>
    public async Task NamedAsync(DeviceInfo info, string? alias)
    {
        _aliases[info.Root] = (info.Id, alias);
        await RememberAsync(info, alias);
    }

    /// <summary>Recuerda el alias de uno que no es destino, o de un celular, que no tiene marca.</summary>
    public async Task RememberAsync(DeviceInfo info, string? alias)
    {
        var of = alias is null ? null : SerialOf(info);
        if (choices.Of(info.Id) is var now && (now.Alias != alias || now.AliasOf != of))
        {
            await choices.ChangeAsync(info.Id, c => c with { Alias = alias, AliasOf = of });
        }
    }

    /// <summary>Lo que distingue a ese volumen de cualquier otro; null, no se sabe.</summary>
    private static string? SerialOf(DeviceInfo info) =>
        info.Identity.Values.GetValueOrDefault("VolumeSerial") ?? info.Identity.Values.GetValueOrDefault("VolumeUUID");

    private string? AliasOf(DeviceInfo info, DeviceChoice chosen)
    {
        if (_aliases.TryGetValue(info.Root, out var its) && its.Id == info.Id)
        {
            return its.Alias;
        }

        // Los que no se cambian por otro (el del equipo, un celular, una carpeta de red) son siempre el de su id.
        var isFixed = info.IsSystem || info.Kind is DeviceKind.Phone or DeviceKind.Network;
        return isFixed || (chosen.AliasOf is { } serial && serial == SerialOf(info)) ? chosen.Alias : null;
    }

    /// <summary>Por qué no se pudo usar como destino; null, ya se puede.</summary>
    public void Problem(string root, Exception? why)
    {
        if (why is null)
        {
            _problems.TryRemove(root, out _);
        }
        else
        {
            _problems[root] = why;
        }
    }

    private Device Of(DeviceInfo info)
    {
        var chosen = choices.Of(info.Id);
        return new Device(info, names.Of(info), chosen.Kind ?? info.Kind, AliasOf(info, chosen), chosen.Visible ?? !info.IsSystem, chosen.CanDelete ?? !info.IsSystem, chosen.CanMove ?? true, chosen.ReadsAhead,
            _problems.TryGetValue(info.Root, out var why) ? engine.Describe(why) : null);
    }
}
