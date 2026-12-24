namespace Xpress.Engine.Copy.Features.Progress;

/// <summary>
/// La velocidad de un destino. La media es de toda la sesión y solo cuenta el tiempo con trabajo: ni pausar ni quedarse
/// sin nada la bajan ni la reinician. La del momento son los últimos segundos enteros, para que no baile.
/// </summary>
internal sealed class TargetSpeed
{
    private static readonly TimeSpan _step = TimeSpan.FromSeconds(1);
    private const int _steps = 3;

    private readonly Queue<double> _recent = new();
    private DateTimeOffset _at;
    private long _counted;
    private long _stepBytes;
    private TimeSpan _stepTime;

    public TimeSpan Working { get; private set; }

    public long Bytes { get; private set; }

    public double Average => Working >= _step ? Bytes / Working.TotalSeconds : 0;

    public double Current => _recent.Count == 0 ? 0 : _recent.Average();

    /// <summary>
    /// Pasa el tiempo hasta <paramref name="now"/> con lo que hacía desde la última vez. Se llama en cada muestra y
    /// antes de cada cambio (empieza, para, se queda sin trabajo): así cada rato cuenta como lo que fue.
    /// </summary>
    /// <param name="written">Todo lo escrito en el destino hasta ahora.</param>
    /// <param name="working">Tenía trabajo y podía hacerlo.</param>
    /// <param name="writing">Tenía algún fichero en curso.</param>
    public void Pass(DateTimeOffset now, long written, bool working, bool writing)
    {
        var time = _at == default ? TimeSpan.Zero : now - _at;
        var bytes = written - _counted;
        (_at, _counted) = (now, written);
        Bytes += bytes;
        if (working)
        {
            Working += time;
        }

        if (!working || !writing)
        {
            // No pasa nada en el dispositivo: 0 al momento, y al volver no arrastra lo de antes.
            _recent.Clear();
            (_stepBytes, _stepTime) = (0, TimeSpan.Zero);
            return;
        }
        _stepBytes += bytes;
        _stepTime += time;
        if (_stepTime < _step)
        {
            return;
        }

        _recent.Enqueue(_stepBytes / _stepTime.TotalSeconds);
        if (_recent.Count > _steps)
        {
            _recent.Dequeue();
        }

        (_stepBytes, _stepTime) = (0, TimeSpan.Zero);
    }

    public SpeedInfo ToInfo() => new(Average, Current, Working);
}

/// <summary>Lo que avanza en un destino.</summary>
internal sealed class TargetProgress
{
    public TargetSpeed Speed { get; private set; } = new();

    /// <summary>Puede empezar ficheros (ni en pausa ni desconectado).</summary>
    public bool CanStart { get; set; }

    /// <summary>Lo que copia está parado (en pausa en el acto, o desconectado).</summary>
    public bool IsHalted { get; set; }

    /// <summary>Lleva demasiado sin contestar.</summary>
    public bool IsSlow { get; set; }

    /// <summary>En cola, en curso o esperando un reintento.</summary>
    public int Open { get; set; }

    /// <summary>En curso, en el orden en que empezaron.</summary>
    public Dictionary<TransferId, TransferInfo> Running { get; } = [];

    public EndingCounts Endings { get; set; } = EndingCounts.None;

    /// <summary>Tiene trabajo y lo hace: pausado entre ficheros, mientras acaba el que tiene.</summary>
    public bool Works => Open > 0 && !IsHalted && (CanStart || Running.Count > 0);

    /// <summary>Sesión nueva: se empieza a contar de cero.</summary>
    public void Restart() => (Speed, Endings) = (new TargetSpeed(), EndingCounts.None);
}
