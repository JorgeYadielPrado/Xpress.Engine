namespace Xpress.Engine.Convert;

/// <summary>Con qué arranca el motor de convertir.</summary>
internal sealed class ConvertOptions
{
    /// <summary>Dónde guarda la cola y lo que necesita mientras trabaja.</summary>
    public required string Folder { get; init; }

    /// <summary>Dónde están FFmpeg y ffprobe. Sin ella, en «ffmpeg», junto al programa, y si no, donde los tenga instalados el sistema.</summary>
    public string? ToolsFolder { get; init; }

    /// <summary>Cuánto se espera a uno que no avanza ni gasta procesador antes de darlo por atascado.</summary>
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromMinutes(2);

    public TimeProvider Time { get; init; } = TimeProvider.System;
}

/// <summary>Lo que se puede cambiar en marcha.</summary>
/// <param name="Parallel">Cuántos se convierten a la vez.</param>
/// <param name="Threads">Cuántos hilos del procesador usa cada uno al comprimir; 0, todos los que haya. Vale para los que empiecen después.</param>
/// <param name="IsPaused">No empieza ninguno más; los que van, se paran.</param>
/// <param name="Readers">Cuántos se miran a la vez al prepararlos.</param>
internal sealed record ConvertSettings(int Parallel = 2, bool IsPaused = false, int Threads = 1, int Readers = 2)
{
    public const int MostParallel = 8;

    public const int MostThreads = 64;

    public const int MostReaders = 8;
}

/// <summary>Con qué cuenta este equipo.</summary>
/// <param name="Version">La de FFmpeg; null si no está.</param>
/// <param name="Accelerations">Las que de verdad comprimen aquí, probadas una a una.</param>
internal sealed record ToolsInfo(bool IsReady, string? Version, IReadOnlyList<AcceleratedCodec> Accelerations);

internal sealed record AcceleratedCodec(Acceleration Acceleration, VideoCodec Codec);
