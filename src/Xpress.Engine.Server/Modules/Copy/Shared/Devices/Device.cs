using Xpress.Engine.Copy;
using Xpress.Engine.Devices;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>Un dispositivo conectado, con lo que se eligió para él.</summary>
/// <param name="Info">Lo que dice el sistema.</param>
/// <param name="Name">El que le pone el sistema.</param>
/// <param name="Visible">Es un destino en cuanto se conecta. El del equipo no: suele ser el origen.</param>
/// <param name="CanDelete">Se puede borrar en él.</param>
/// <param name="CanMove">Se puede mover lo que hay en él. Mover borra el original: también hace falta que se pueda borrar.</param>
/// <param name="ReadsAhead">Si se lee algo de él por adelantado; null, lo que diga su tipo.</param>
/// <param name="Problem">Por qué no se pudo usar como destino.</param>
/// <param name="Uuid">Qué aparato es: lo lleva escrito y no cambia nunca. Null, no lo lleva.</param>
internal sealed record Device(DeviceInfo Info, string Name, DeviceKind Kind, string? Alias, bool Visible, bool CanDelete, bool CanMove, bool? ReadsAhead, string? Problem, Guid? Uuid)
{
    /// <summary>Lo monta el sistema como una carpeta. Un celular, no.</summary>
    public bool IsFolder => !DevicePath.IsAddress(Info.Root);

    /// <summary>El destino que es, si lo es: mejor uno conectado.</summary>
    public TargetSnapshot? TargetIn(IReadOnlyList<TargetSnapshot> targets) => targets.Where(t => Holds(t.Root)).MaxBy(t => t.IsConnected);

    /// <summary>Esa ruta es él o está dentro.</summary>
    public bool Holds(string path) => DevicePaths.WithSeparator(path).StartsWith(DevicePaths.WithSeparator(Info.Root), StringComparison.OrdinalIgnoreCase);
}
