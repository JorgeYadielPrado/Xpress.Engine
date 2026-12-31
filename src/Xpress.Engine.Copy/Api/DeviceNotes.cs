using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Marker;

namespace Xpress.Engine.Copy;

/// <summary>
/// Un texto tuyo escrito en un aparato, junto a su marca de sesión: viaja con él y otro equipo lo puede leer. El motor no lo mira.
/// </summary>
internal sealed class DeviceNotes
{
    private readonly ProbeKit _kit;
    private readonly IDevices _devices;

    internal DeviceNotes(ProbeKit kit, IDevices devices) => (_kit, _devices) = (kit, devices);

    /// <summary>La del aparato que tiene esa raíz, sea destino o no. Null si no tiene marca, no se deja leer o no contesta.</summary>
    public async Task<DeviceNote?> ReadAsync(string root) =>
        (await _kit.TryAsync(() => _devices.At(root).Marker.Note(root)).ConfigureAwait(false)).Value;

    /// <summary>Qué lleva escrito el aparato de esa raíz, sea destino o no: quién es y qué copia lleva. Sin <c>Read</c>, no se sabe todavía.</summary>
    public async Task<MarkerSeen> LookAsync(string root) => (await _kit.TryAsync(() => _devices.At(root).Marker.Look(root)).ConfigureAwait(false)).Value;

    /// <summary>
    /// Cambia la de un destino (vacía, la quita). Encola y vuelve: se escribe ya si tiene marca, o con ella al copiarle algo. Se conserva
    /// al empezar otra sesión. Si el aparato no la guarda (lleno, solo lectura, un celular), no pasa nada.
    /// </summary>
    public void Write(CopyTarget target, string note)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(note);
        if (note.Length > DeviceNote.Longest)
        {
            throw Texts.Error(m => new ArgumentException(m), TextKey.NoteTooLong, DeviceNote.Longest);
        }

        _kit.Inbox.Post(new SetNote(target.Id, note));
    }
}
