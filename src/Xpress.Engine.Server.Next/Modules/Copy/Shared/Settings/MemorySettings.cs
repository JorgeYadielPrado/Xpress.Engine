using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;

/// <param name="Preset">Con «basic» o «balanced» manda el nivel, resuelto para este equipo; con «advanced», lo demás.</param>
/// <param name="SharedRam">El techo de toda la RAM de copia, en bytes. Sin él, la del equipo menos <paramref name="KeepFreeRam"/>.</param>
/// <param name="ProcessRam">Lo leído que puede esperar en cada destino.</param>
/// <param name="ExtraRam">Lo que se le deja de más si otro destino necesita el mismo fichero.</param>
/// <param name="LimitRam">Que ningún destino pase de ahí, ni con sitio libre.</param>
internal sealed record MemorySettings(
    MemoryPreset Preset = MemoryPreset.Basic, MemoryMode Mode = MemoryMode.Bounded, BlockMemory Blocks = BlockMemory.Managed, long? SharedRam = null,
    long ProcessRam = 512L * 1024 * 1024, long ExtraRam = 256L * 1024 * 1024, long KeepFreeRam = 1024L * 1024 * 1024, bool LimitRam = false)
{
    public MemoryOptions ToOptions() => new()
    {
        Preset = Preset,
        Mode = Mode,
        Blocks = Blocks,
        SharedRam = SharedRam,
        ProcessRam = ProcessRam,
        ExtraRam = ExtraRam,
        KeepFreeRam = KeepFreeRam,
        LimitRam = LimitRam,
    };
}
