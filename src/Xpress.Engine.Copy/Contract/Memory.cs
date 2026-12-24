namespace Xpress.Engine.Copy;

/// <summary>Qué hace el lector compartido cuando un destino va lento a mitad de fichero.</summary>
internal enum MemoryMode
{
    /// <summary>
    /// El lector no espera a ningún destino: su carril no tiene tope y solo frena el techo de RAM
    /// (<see cref="MemoryOptions.SharedRam"/>). Los rápidos se adelantan.
    /// </summary>
    Throughput,

    /// <summary>
    /// Si el fichero cabe en la RAM libre (y no se limita la RAM) va entero al carril;
    /// si no, el carril tiene sitio para <see cref="MemoryOptions.ProcessRam"/> +
    /// <see cref="MemoryOptions.ExtraRam"/> y el lector espera al destino más lento. RAM predecible. Por defecto.
    /// </summary>
    Bounded,
}

/// <summary>Dónde viven los búferes de los trozos compartidos.</summary>
internal enum BlockMemory
{
    /// <summary>Arrays del runtime. A los dos segundos de no copiar nada se pide al recolector que devuelva la RAM. Por defecto.</summary>
    Managed,

    /// <summary>Memoria nativa alineada a 4 KB, fuera del recolector: se devuelve al sistema en el acto.</summary>
    Native,
}

/// <summary>Nivel de memoria. El motor lo resuelve para la RAM del equipo: el cliente no repite números.</summary>
internal enum MemoryPreset
{
    /// <summary>PC de ~4 GB: acotado, 2 GB de techo, 512 MB por destino sin extra, RAM limitada y 1 GB libre.</summary>
    Basic,

    /// <summary>PC de ~8 GB: los rápidos se adelantan, 4 GB de techo, 512 MB + 512 MB por destino y 1 GB libre.</summary>
    Balanced,

    /// <summary>Sin preset: mandan los valores de <see cref="MemoryOptions"/>. Por defecto.</summary>
    Advanced,
}

/// <summary>La RAM libre del sistema (la sonda se cambia en los tests).</summary>
internal interface IMemoryProbe
{
    /// <summary>Bytes libres, o null si no se sabe.</summary>
    public long? AvailableRam();
}

/// <summary>La memoria de la copia: cuánta RAM se usa para repartir lo leído y cómo.</summary>
internal sealed record MemoryOptions
{
    private readonly long? _sharedRam;
    private readonly long _processRam = 512L * 1024 * 1024;
    private readonly long _extraRam = 256L * 1024 * 1024;
    private readonly long _keepFreeRam = 1024L * 1024 * 1024;

    /// <summary>Nivel de memoria. Con Básico o Intermedio, el preset manda sobre los valores sueltos.</summary>
    public MemoryPreset Preset { get; init; } = MemoryPreset.Advanced;

    public MemoryMode Mode { get; init; } = MemoryMode.Bounded;

    /// <summary>Dónde viven los búferes. Se fija al crear el motor.</summary>
    public BlockMemory Blocks { get; init; } = BlockMemory.Managed;

    /// <summary>
    /// Techo de toda la RAM de trozos compartidos. Null: la RAM del equipo menos <see cref="KeepFreeRam"/>.
    /// Se fija al crear el motor; nunca baja del trozo compartido.
    /// </summary>
    public long? SharedRam
    {
        get => _sharedRam;
        init => _sharedRam = value is <= 0 ? throw Invalid(nameof(SharedRam), TextKey.SharedRamPositive) : value;
    }

    /// <summary>RAM leída y aún sin escribir que puede tener cada destino. Por defecto 512 MB. Un destino puede tener la suya (<see cref="TargetConfig.MaxRam"/>).</summary>
    public long ProcessRam
    {
        get => _processRam;
        init => _processRam = value <= 0 ? throw Invalid(nameof(ProcessRam), TextKey.ProcessRamPositive) : value;
    }

    /// <summary>Margen sobre <see cref="ProcessRam"/> con el que un destino aún entra en otra lectura. Por defecto 256 MB.</summary>
    public long ExtraRam
    {
        get => _extraRam;
        init => _extraRam = value < 0 ? throw Invalid(nameof(ExtraRam), TextKey.ExtraRamNegative) : value;
    }

    /// <summary>RAM del sistema que se deja libre al decidir cuánta toma una lectura. Con <see cref="LimitRam"/>, además, el lector no sigue mientras haya menos. Por defecto 1 GB.</summary>
    public long KeepFreeRam
    {
        get => _keepFreeRam;
        init => _keepFreeRam = value < 0 ? throw Invalid(nameof(KeepFreeRam), TextKey.KeepFreeRamNegative) : value;
    }

    /// <summary>
    /// Limitar la RAM: ningún destino pasa de <see cref="ProcessRam"/> + <see cref="ExtraRam"/>, ni con
    /// un fichero que cabría en la libre, ni sumando dos ficheros. Por defecto, no.
    /// </summary>
    public bool LimitRam { get; init; }

    private static ArgumentOutOfRangeException Invalid(string name, TextKey key) =>
        Texts.Error(m => new ArgumentOutOfRangeException(name, m), key);
}

/// <summary>Los valores de memoria efectivos de un motor: todos concretos y ya ajustados al equipo.</summary>
internal sealed record MemoryProfile(
    MemoryPreset Preset,
    MemoryMode Mode,
    long SharedRam,
    long ProcessRam,
    long ExtraRam,
    long KeepFreeRam,
    bool LimitRam)
{
    /// <summary>La RAM de un destino: la suya o la de todos, nunca menos de un trozo. Con menos ocupada, se lee para él.</summary>
    public long RamOf(TargetConfig config, int chunk) => Math.Max(chunk, config.MaxRam ?? ProcessRam);

    /// <summary>Hasta dónde se puede llenar: su RAM más la extra. Con menos ocupada, se suma a lo que se lea para otro.</summary>
    public long CapOf(TargetConfig config, int chunk) => RamOf(config, chunk) + ExtraRam;
}

/// <summary>Los tres niveles de memoria y sus valores, iguales para cualquier cliente.</summary>
internal static class MemoryPresets
{
    private const long _gb = 1024L * 1024 * 1024;
    private const long _mb = 1024L * 1024;

    public const long BasicSharedRam = 2 * _gb;
    public const long BalancedSharedRam = 4 * _gb;
    public const long PresetProcessRam = 512 * _mb;
    public const long BalancedExtraRam = 512 * _mb;
    public const long PresetKeepFreeRam = 1 * _gb;

    /// <summary>PC objetivo de Básico, y la RAM que se supone si el sistema no la da: ~4 GB.</summary>
    public const long BasicMachineRam = 4 * _gb;

    // Hasta 6 GB se recomienda Básico y hasta 10 GB, Intermedio: un equipo de 8 GB no siempre enseña 8 GB exactos.
    private const long _basicMaxMachineRam = 6 * _gb;
    private const long _balancedMaxMachineRam = 10 * _gb;

    public static IReadOnlyList<MemoryPreset> All { get; } = [MemoryPreset.Basic, MemoryPreset.Balanced, MemoryPreset.Advanced];

    /// <summary>La RAM del equipo que ve el runtime; si no la da, la de un PC de 4 GB.</summary>
    public static long MachineRam()
    {
        var total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        return total > 0 ? total : BasicMachineRam;
    }

    /// <summary>
    /// Una memoria pedida en marcha, lista para usarse: un preset se resuelve otra vez para este equipo, y los valores sueltos
    /// tienen los mismos límites que al crear el motor. Si no valen, lanza.
    /// </summary>
    public static MemoryProfile Checked(MemoryProfile asked, int chunk)
    {
        var profile = For(asked.Preset, MachineRam(), chunk) ?? asked;
        _ = new MemoryOptions
        {
            SharedRam = profile.SharedRam,
            ProcessRam = profile.ProcessRam,
            ExtraRam = profile.ExtraRam,
            KeepFreeRam = profile.KeepFreeRam,
        };
        return profile;
    }

    /// <summary>
    /// Los valores de un preset para un equipo de <paramref name="machineRam"/> bytes. El techo se recorta
    /// a RAM − reserva y nunca baja del trozo. Avanzado no impone nada: null.
    /// </summary>
    public static MemoryProfile? For(MemoryPreset preset, long machineRam, int chunk)
    {
        if (preset == MemoryPreset.Advanced)
        {
            return null;
        }

        var total = machineRam > 0 ? machineRam : BasicMachineRam;
        var ceiling = preset == MemoryPreset.Basic ? BasicSharedRam : BalancedSharedRam;
        var shared = Math.Max(chunk, Math.Min(ceiling, total - PresetKeepFreeRam));
        return preset == MemoryPreset.Basic
            ? new MemoryProfile(preset, MemoryMode.Bounded, shared, PresetProcessRam, 0, PresetKeepFreeRam, LimitRam: true)
            : new MemoryProfile(preset, MemoryMode.Throughput, shared, PresetProcessRam, BalancedExtraRam, PresetKeepFreeRam, LimitRam: false);
    }

    /// <summary>El perfil con el que se crea un motor: el del preset o, con Avanzado, los valores sueltos.</summary>
    public static MemoryProfile Resolve(MemoryOptions options, long machineRam, int chunk) =>
        For(options.Preset, machineRam, chunk) ?? new MemoryProfile(
            MemoryPreset.Advanced,
            options.Mode,
            Math.Max(chunk, options.SharedRam ?? (machineRam > 0 ? machineRam : BasicMachineRam) - options.KeepFreeRam),
            options.ProcessRam,
            options.ExtraRam,
            options.KeepFreeRam,
            options.LimitRam);

    /// <summary>El nivel recomendado para la RAM del equipo (~4 GB Básico, ~8 GB Intermedio, más: Avanzado). Solo recomienda.</summary>
    public static MemoryPreset Recommend(long machineRam) =>
        machineRam <= _basicMaxMachineRam ? MemoryPreset.Basic
        : machineRam <= _balancedMaxMachineRam ? MemoryPreset.Balanced
        : MemoryPreset.Advanced;

    /// <summary>Nombre estable del preset (ajustes, HTTP).</summary>
    public static string Name(MemoryPreset preset) => preset switch
    {
        MemoryPreset.Basic => "basic",
        MemoryPreset.Balanced => "balanced",
        _ => "advanced",
    };

    /// <summary>Lee un nombre de preset; desconocido o vacío no vale.</summary>
    public static bool TryParse(string? name, out MemoryPreset preset)
    {
        foreach (var candidate in All)
        {
            if (Name(candidate) != name)
            {
                continue;
            }

            preset = candidate;
            return true;
        }
        preset = MemoryPreset.Basic;
        return false;
    }
}

/// <summary>
/// Freno de diagnóstico: pasa por cada lectura y escritura de datos antes de hacerla (simular un disco
/// lento, contar). No es un ajuste de copia: el motor no se frena solo.
/// </summary>
internal interface IIoThrottle
{
    public Task BeforeReadAsync(string path, int size);

    public Task BeforeWriteAsync(TargetId target, int size);

    /// <summary>Antes de asegurar en el disco un destino, al mover. Si lanza un error de disco, el origen se queda.</summary>
    public void BeforeSecure(string destination)
    {
    }
}
