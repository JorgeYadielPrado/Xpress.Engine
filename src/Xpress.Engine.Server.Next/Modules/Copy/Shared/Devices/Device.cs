using Xpress.Engine.Devices;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

/// <summary>Un dispositivo conectado, con lo que se eligió para él.</summary>
/// <param name="Info">Lo que dice el sistema.</param>
/// <param name="Name">El que le pone el sistema.</param>
/// <param name="Visible">Es un destino en cuanto se conecta. El del equipo no: suele ser el origen.</param>
/// <param name="CanDelete">Se puede borrar en él.</param>
/// <param name="ReadsAhead">Si se lee algo de él por adelantado; null, lo que diga su tipo.</param>
/// <param name="Problem">Por qué no se pudo usar como destino.</param>
internal sealed record Device(DeviceInfo Info, string Name, DeviceKind Kind, string? Alias, bool Visible, bool CanDelete, bool? ReadsAhead, string? Problem)
{
    /// <summary>Lo monta el sistema como una carpeta. Un celular, no.</summary>
    public bool IsFolder => DevicePaths.IsFolder(Info.Root);

    /// <summary>Esa ruta es él o está dentro.</summary>
    public bool Holds(string path) => DevicePaths.WithSeparator(path).StartsWith(DevicePaths.WithSeparator(Info.Root), StringComparison.OrdinalIgnoreCase);
}
