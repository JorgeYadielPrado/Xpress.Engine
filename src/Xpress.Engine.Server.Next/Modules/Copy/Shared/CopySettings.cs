using System.Globalization;
using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared;

/// <summary>Los ajustes de copiar. Lo que vale cada uno lo comprueba el motor.</summary>
internal sealed record CopySettings
{
    /// <summary>Los idiomas que hay.</summary>
    internal enum TextLanguage { Es, En }

    /// <param name="Language">El de todos los textos.</param>
    /// <param name="MoveRemoval">Qué se hace con el origen al mover, si no se dice otra cosa.</param>
    /// <param name="SessionHours">Cuánto se reconoce un dispositivo que vuelve, para seguir con lo que tenía.</param>
    /// <param name="PauseMinutes">Lo más que dura una pausa olvidada. Sin él, hasta que alguien la quite.</param>
    /// <param name="KeepAwake">Que el equipo no se duerma con trabajo pendiente.</param>
    internal sealed record GeneralGroup(
        TextLanguage Language = TextLanguage.Es, SourceRemoval MoveRemoval = SourceRemoval.Recycle, ushort SessionHours = 24, ushort? PauseMinutes = null, bool KeepAwake = true);

    /// <param name="SharedChunk">Lo que se lee de una vez para todos los discos, en bytes.</param>
    /// <param name="SmallFiles">Cómo se copian los pequeños.</param>
    /// <param name="SmallFileLimit">Hasta cuántos bytes es pequeño.</param>
    /// <param name="AutoRequeueNoRoom">Lo que no cabía entra solo cuando hay sitio.</param>
    internal sealed record FilesGroup(
        bool CopyEmptyFiles = false, int SharedChunk = 7 * 1024 * 1024, SmallFileCopy SmallFiles = SmallFileCopy.Direct, long SmallFileLimit = 1024 * 1024, bool AutoRequeueNoRoom = true);

    /// <param name="Preset">Con «basic» o «balanced» manda el nivel, resuelto para este equipo; con «advanced», lo demás.</param>
    /// <param name="SharedRam">El techo de toda la RAM de copia, en bytes. Sin él, la del equipo menos <paramref name="KeepFreeRam"/>.</param>
    /// <param name="ProcessRam">Lo leído que puede esperar en cada destino.</param>
    /// <param name="ExtraRam">Lo que se le deja de más si otro destino necesita el mismo fichero.</param>
    /// <param name="LimitRam">Que ningún destino pase de ahí, ni con sitio libre.</param>
    internal sealed record MemoryGroup(
        MemoryPreset Preset = MemoryPreset.Basic, MemoryMode Mode = MemoryMode.Bounded, BlockMemory Blocks = BlockMemory.Managed, long? SharedRam = null,
        long ProcessRam = 512L * 1024 * 1024, long ExtraRam = 256L * 1024 * 1024, long KeepFreeRam = 1024L * 1024 * 1024, bool LimitRam = false);

    public GeneralGroup General { get; init; } = new();

    public FilesGroup Files { get; init; } = new();

    public MemoryGroup Memory { get; init; } = new();

    private CultureInfo Culture => CultureInfo.GetCultureInfo(General.Language == TextLanguage.En ? "en" : "es");

    private TimeSpan? PauseLimit => General.PauseMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null;

    private MemoryProfile Profile => MemoryPresets.Resolve(ForMemory(), MemoryPresets.MachineRam(), Files.SharedChunk);

    /// <summary>Con qué se crea el motor.</summary>
    public EngineOptions ForEngine() => new()
    {
        Culture = Culture,
        CopyEmptyFiles = Files.CopyEmptyFiles,
        SharedChunk = Files.SharedChunk,
        SessionMarkerValidity = TimeSpan.FromHours(General.SessionHours),
        KeepAwake = General.KeepAwake,
        PauseLimit = PauseLimit,
        Memory = ForMemory(),
    };

    private MemoryOptions ForMemory() => new()
    {
        Preset = Memory.Preset,
        Mode = Memory.Mode,
        Blocks = Memory.Blocks,
        SharedRam = Memory.SharedRam,
        ProcessRam = Memory.ProcessRam,
        ExtraRam = Memory.ExtraRam,
        KeepFreeRam = Memory.KeepFreeRam,
        LimitRam = Memory.LimitRam,
    };

    /// <summary>Con qué se añade un destino.</summary>
    public TargetConfig ForTarget() => new()
    {
        SmallFiles = Files.SmallFiles,
        SmallFileLimit = Files.SmallFileLimit,
        AutoRequeueNoRoom = Files.AutoRequeueNoRoom,
    };

    /// <summary>Lo que se puede cambiar mientras copia.</summary>
    public Task ApplyAsync(CopyEngine engine)
    {
        engine.Culture = Culture;
        engine.SetPauseLimit(PauseLimit);
        return engine.Memory.ApplyAsync(Profile);
    }

    /// <summary>Si hay algo que solo vale al arrancar y no es lo que había entonces.</summary>
    public bool NeedsRestart(CopySettings atStart) => OnlyAtStart != atStart.OnlyAtStart;

    private (ushort, bool, bool, int, BlockMemory, long) OnlyAtStart =>
        (General.SessionHours, General.KeepAwake, Files.CopyEmptyFiles, Files.SharedChunk, Memory.Blocks, Profile.SharedRam);
}
