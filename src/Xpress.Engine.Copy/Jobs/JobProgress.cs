namespace Xpress.Engine.Copy;

/// <summary>
/// Cómo va una tirada (<see cref="CopyJob.GetProgress"/>): sus ficheros por estado y sus bytes, con
/// todos sus destinos juntos. Un fichero hacia dos destinos son dos transferencias y cuenta dos veces.
/// </summary>
public sealed record JobProgress
{
    /// <summary>La tirada (<see cref="CopyJob.Id"/>).</summary>
    public required long JobId { get; init; }

    /// <summary>Transferencias de la tirada (un fichero por destino) planificadas hasta ahora.</summary>
    public required int Files { get; init; }

    /// <summary>En cola, esperando un reintento o con su dispositivo desconectado.</summary>
    public required int FilesPending { get; init; }

    /// <summary>Copiándose ahora.</summary>
    public required int FilesRunning { get; init; }

    /// <summary>Copiados y verificados, con su nombre final.</summary>
    public required int FilesCompleted { get; init; }

    /// <summary>Omitidos (ya estaban igual, vacíos, «No caben»…).</summary>
    public required int FilesSkipped { get; init; }

    /// <summary>Fallidos sin más reintentos.</summary>
    public required int FilesFailed { get; init; }

    /// <summary>Cancelados.</summary>
    public required int FilesCancelled { get; init; }

    /// <summary>Bytes de todas sus transferencias.</summary>
    public required long Bytes { get; init; }

    /// <summary>Bytes de lo ya copiado entero.</summary>
    public required long BytesCompleted { get; init; }

    /// <summary>Bytes ya escritos de lo que se copia ahora.</summary>
    public required long BytesWriting { get; init; }

    /// <summary>Bytes de lo que ya no se va a copiar más: copiado, omitido, fallido o cancelado.</summary>
    public required long BytesSettled { get; init; }

    /// <summary>Todo lo tirado hasta ahora ya se recorrió: <see cref="Files"/> no va a crecer salvo con <see cref="CopyJob.Add(string)"/>.</summary>
    public required bool IsPlanned { get; init; }

    /// <summary>Terminó (<see cref="CopyJob.Completion"/>).</summary>
    public required bool IsFinished { get; init; }

    /// <summary>
    /// Porcentaje para una barra: lo que ya no está pendiente (<see cref="BytesSettled"/>) más lo
    /// escrito de lo que se copia, sobre <see cref="Bytes"/>. Sin terminar nunca llega a 100.
    /// </summary>
    public double Percent
    {
        get
        {
            if (IsFinished) return 100;
            if (Bytes <= 0) return 0;
            return Math.Min(99.9, 100.0 * (BytesSettled + BytesWriting) / Bytes);
        }
    }
}
