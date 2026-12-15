namespace Xpress.Engine.Copy.Internal;

internal enum TransferState { Pending, Running, Completed, Skipped, Failed, Cancelled }

/// <summary>Un fichero hacia un destino. Su estado solo se cambia bajo <see cref="CopyEngine.Sync"/>.</summary>
internal sealed class Transfer
{
    private long _bytesWritten;

    public Transfer(long id, CopyJob job, Target target, string volume, SourceFile file, string destinationPath)
    {
        Id = id;
        Job = job;
        Target = target;
        Volume = volume;
        _file = file;
        DestinationPath = destinationPath;
    }

    public long Id { get; }
    public CopyJob Job { get; }
    public Target Target { get; }
    /// <summary>Volumen del origen: decide qué lector compartido la atiende. Cambia si se cambia el lector. Bajo <see cref="CopyEngine.Sync"/>.</summary>
    public string Volume { get; set; }
    /// <summary>Ruta final. Cambia si el dispositivo vuelve con otra raíz. Bajo <see cref="CopyEngine.Sync"/>.</summary>
    public string DestinationPath { get; set; }

    /// <summary>
    /// Tamaño y fecha del origen. Se vuelven a leer al empezar cada intento, por si el fichero
    /// cambió desde que se planificó. Se cambia bajo <see cref="CopyEngine.Sync"/>.
    /// </summary>
    public SourceFile File
    {
        get => _file;
        set
        {
            if (Tracked) Job.Track(this, State, State, _file.Length, value.Length);
            _file = value;
        }
    }

    private SourceFile _file;

    /// <summary>Cuándo empezó a escribirse (el último intento).</summary>
    public DateTime? StartedUtc { get; set; }

    public TransferInfo Info => new(Id, Job.Id, Target.Id, File.FullPath, DestinationPath, File.Length);

    /// <summary>Su estado. Al cambiar, mueve los contadores de su tirada (<see cref="CopyJob.GetProgress"/>).</summary>
    public TransferState State
    {
        get => _state;
        set
        {
            if (value == _state) return;
            if (Tracked) Job.Track(this, _state, value, _file.Length, _file.Length);
            _state = value;
        }
    }

    private TransferState _state = TransferState.Pending;

    /// <summary>Ya cuenta en su tirada (<see cref="CopyJob.Attach"/>).</summary>
    public bool Tracked { get; set; }

    /// <summary>Ya se entregó a este destino en la sesión: se copia, pero no cuenta. Bajo <see cref="CopyEngine.Sync"/>.</summary>
    public bool IsRecopy { get; set; }

    /// <summary>
    /// Recopia de algo entregado que ya no está en el dispositivo (se borró). Sigue siendo recopia (no
    /// se cobra otra vez), pero cuenta en los totales desde que se planifica, como un fichero nuevo:
    /// el usuario ve desde el principio cuánto va a haber. Bajo <see cref="CopyEngine.Sync"/>.
    /// </summary>
    public bool Returning { get; set; }

    /// <summary>Cuenta en los totales del dispositivo mientras se copia: nuevo o recopia de algo borrado.</summary>
    public bool CountsAsNew => !IsRecopy || Returning;
    public int Attempts { get; set; }

    /// <summary>Se pidió copiarlo primero, y en qué orden se pidió. Bajo <see cref="CopyEngine.Sync"/>.</summary>
    public bool First { get; set; }
    public long FirstOrder { get; set; }

    /// <summary>Lo quitaron de la lista de trabajo: al cancelarse no se recuerda. Bajo <see cref="CopyEngine.Sync"/>.</summary>
    public bool RemovedFromWork { get; set; }

    /// <summary>Por qué se omitió (al mover, solo «ya está» cuenta como entregado). Bajo <see cref="CopyEngine.Sync"/>.</summary>
    public ReasonCode? SkipCode { get; set; }

    /// <summary>Por qué falló del todo (para la lista de trabajo). Bajo <see cref="CopyEngine.Sync"/>.</summary>
    public string? FailReason { get; set; }

    /// <summary>Falló por un error que no es definitivo: se recopia solo si su dispositivo se desconecta o vuelve.</summary>
    public bool Transient { get; set; }

    /// <summary>Ya se avisó de que espera porque el dispositivo está ocupado (se avisa una vez). Bajo <c>Sync</c>.</summary>
    public bool BusyNoted { get; set; }

    /// <summary>Viene de un diario: puede que ya se completara justo antes del apagón. Bajo <see cref="CopyEngine.Sync"/>.</summary>
    public bool Restored { get; set; }

    /// <summary>Ya abrió su fichero y escribe (los demás en curso son ficheros leídos que esperan turno).</summary>
    public volatile bool Writing;

    /// <summary>
    /// Va copiado entero por su destino (<see cref="PartFiles.IsDirect"/>), decidido al ponerlo en cola.
    /// Bajo <see cref="CopyEngine.Sync"/>.
    /// </summary>
    public bool Direct;

    /// <summary>Está en la cola de su lector. Falso mientras espera un reintento.</summary>
    public bool Queued { get; set; }

    /// <summary>
    /// Se completa cuando el engine deja de seguirla (terminó, falló del todo o se canceló y soltó su
    /// parcial). Para esperar a que una cancelación sea real.
    /// </summary>
    public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Se cancela cuando el usuario cancela este fichero o el trabajo.</summary>
    public CancellationTokenSource Cts { get; } = new();

    /// <summary>Se marcó para cancelar (bajo el candado), aunque el token se cancele un instante después.</summary>
    public bool Cancelling { get; set; }

    public bool IsCancelled => Cancelling || Cts.IsCancellationRequested;

    public long BytesWritten => Interlocked.Read(ref _bytesWritten);
    public void AddBytes(long bytes) => Interlocked.Add(ref _bytesWritten, bytes);
    public long ResetBytes() => Interlocked.Exchange(ref _bytesWritten, 0);

    public bool IsTerminal => State is TransferState.Completed or TransferState.Skipped
        or TransferState.Failed or TransferState.Cancelled;
}
