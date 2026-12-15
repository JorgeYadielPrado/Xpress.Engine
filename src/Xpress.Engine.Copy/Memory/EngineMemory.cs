using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy;

/// <summary>
/// La memoria de un engine (<see cref="CopyEngine.Memory"/>): con qué nivel se creó, sus valores
/// efectivos y los ajustes que se cambian en marcha. Los valores de partida salen de
/// <see cref="EngineOptions"/>.
/// </summary>
public sealed class EngineMemory
{
    private readonly MemoryManager _ram;

    internal EngineMemory(MemoryManager ram) => _ram = ram;

    /// <summary>RAM compartida efectiva (la configurada al crear el engine, o la automática).</summary>
    public long SharedRam => _ram.Shared.Capacity;

    /// <summary>
    /// Bytes de búferes nativos vivos (en uso o guardados en los pools), con
    /// <see cref="BlockMemory.Native"/>. Siempre 0 con <see cref="BlockMemory.Managed"/>.
    /// </summary>
    public long NativeLiveBytes => _ram.NativeLiveBytes();

    /// <summary>
    /// Nivel de memoria con el que se creó el engine (ver <see cref="EngineOptions.Preset"/>). Un
    /// preset se resuelve para este equipo y no deja valores sueltos a medias.
    /// </summary>
    public MemoryPreset Preset => _ram.Preset;

    /// <summary>
    /// Valores de memoria del engine. Con Básico o Intermedio, ya vienen recortados a la RAM del
    /// equipo; con Avanzado, reflejan lo que se pidió al crear el engine. El techo del perfil es el
    /// objetivo: el efectivo es <see cref="SharedRam"/> hasta que se cree otro engine.
    /// </summary>
    public MemoryProfile Profile => _ram.Profile;

    /// <summary>
    /// Aplica un perfil de memoria. Los topes por dispositivo y la reserva cambian al momento; el
    /// techo compartido solo cambia al crear otro engine. Devuelve <c>true</c> si el techo cambia y
    /// hace falta reiniciar. Con un preset, el engine lo vuelve a resolver para este equipo.
    /// </summary>
    public bool Apply(MemoryProfile profile) => _ram.Apply(profile);

    /// <summary>«Limitar RAM» (ver <see cref="EngineOptions.LimitRam"/>). Se puede cambiar en marcha.</summary>
    public bool LimitRam
    {
        get => _ram.LimitRam;
        set => _ram.LimitRam = value;
    }

    /// <summary>
    /// Qué hace el lector con un destino lento a mitad de fichero (ver <see cref="EngineOptions.MemoryMode"/>).
    /// Se puede cambiar en marcha; afecta a los ficheros que empiecen después.
    /// </summary>
    public MemoryMode Mode
    {
        get => _ram.Mode;
        set => _ram.Mode = value;
    }

    /// <summary>«RAM por proceso» (ver <see cref="EngineOptions.ProcessRam"/>). Se puede cambiar en marcha.</summary>
    public long ProcessRam
    {
        get => _ram.ProcessRam;
        set => _ram.ProcessRam = value;
    }

    /// <summary>«RAM extra por proceso» (ver <see cref="EngineOptions.ExtraRam"/>). Se puede cambiar en marcha.</summary>
    public long ExtraRam
    {
        get => _ram.ExtraRam;
        set => _ram.ExtraRam = value;
    }

    /// <summary>«RAM libre» (ver <see cref="EngineOptions.KeepFreeRam"/>). Se puede cambiar en marcha.</summary>
    public long KeepFreeRam
    {
        get => _ram.KeepFreeRam;
        set => _ram.KeepFreeRam = value;
    }
}
