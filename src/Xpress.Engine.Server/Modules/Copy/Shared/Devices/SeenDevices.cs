using System.Collections.Concurrent;
using Xpress.Engine.Copy;
using Xpress.Engine.Devices;
using Xpress.Engine.Server.Shared;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>Los dispositivos que hay. Se miran en un solo sitio, cada poco; preguntar aquí no toca ninguno.</summary>
internal sealed class SeenDevices(DeviceChoices choices, DeviceNames names, DeviceAliases aliases, Lookalikes lookalikes, CopyEngine engine, CopyErrors errors)
{
    private readonly ConcurrentDictionary<string, Exception> _problems = new(StringComparer.OrdinalIgnoreCase);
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

        aliases.Keep(devices);
        lookalikes.Keep(devices);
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
        return new Device(info, names.Of(info), chosen.Kind ?? info.Kind, aliases.Of(info), chosen.Visible ?? !info.IsSystem, chosen.CanDelete ?? !info.IsSystem, chosen.CanMove ?? true, chosen.ReadsAhead,
            _problems.TryGetValue(info.Root, out var why) ? engine.Describe(why) : null,
            lookalikes.Of(info));
    }
}
