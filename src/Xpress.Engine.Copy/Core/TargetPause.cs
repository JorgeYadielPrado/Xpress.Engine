namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// El estado de pausa de un destino, con un solo dueño. Junta las tres causas (la pausa general del
/// engine, la del destino «ya» y la del destino «entre ficheros») y contesta lo que preguntan los
/// demás: si puede empezar un fichero, si debe parar a mitad, si el rato cuenta como pausa y qué se
/// enseña. Un cambio de pausa nuevo toca solo esta clase.
/// <para>Candado hoja: no coge ningún otro. Se decide bajo el candado y se despierta (cancelar,
/// completar) fuera de él: quien espera puede seguir en ese mismo hilo y necesitar otro candado.</para>
/// <para>Las preguntas leen un estado precalculado con una lectura <c>volatile</c>, sin candado:
/// <see cref="CanStartFile"/> se pregunta bajo <c>CopyEngine.Sync</c> por cada fichero candidato.</para>
/// </summary>
internal sealed class TargetPause
{
    private enum Self { None, NextFile, Now }

    // Bits del estado precalculado.
    private const int StopBit = 1, HoldBit = 2, StartBit = 4, ByItselfBit = 8, PausedBit = 16, DeletingBit = 32, NextFileBit = 64;

    private readonly Lock _sync = new();
    private bool _engine;          // pausa general
    private Self _self;            // la del destino: «ya» manda sobre «entre ficheros»
    private int _deleting;         // borrados en curso en el destino: paran la escritura mientras duran
    private bool _deleteFinishesFile;   // un borrado no para a mitad de fichero (un teléfono: espera a que acabe)
    private bool _pauseFinishesFile;    // la pausa general termina el fichero en curso (TargetConfig.Pause = NextFile)
    private volatile int _state = StartBit;
    private TaskCompletionSource _open = NewOpen(completed: true);
    private TaskCompletionSource _deleted = NewOpen(completed: true);   // se completa al acabar los borrados
    private CancellationTokenSource _stopped = new();

    public TargetPause(bool enginePaused)
    {
        if (enginePaused) EnginePaused();
    }

    // ---- Preguntas ----

    /// <summary>Puede empezar un fichero: ni pausa general ni la suya (de ningún tipo).</summary>
    public bool CanStartFile => (_state & StartBit) != 0;

    /// <summary>Debe parar a mitad de fichero (la puerta está cerrada): pausa general o la suya «ya».</summary>
    public bool MustStop => (_state & StopBit) != 0;

    /// <summary>Pausado «entre ficheros»: lo que tiene en curso sigue, sin empezar otro.</summary>
    public bool Holding => (_state & HoldBit) != 0;

    /// <summary>Pausado él (no por la pausa general): sigue pausado al continuar el engine.</summary>
    public bool ByItself => (_state & ByItselfBit) != 0;

    /// <summary>Se cancela en el momento en que hay que parar. Sirve para despertar esperas.</summary>
    public CancellationToken StoppedToken
    {
        get { lock (_sync) return _stopped.Token; }
    }

    /// <summary>Espera a que no quede ningún borrado en curso en el destino.</summary>
    public async Task WaitDeleteAsync(CancellationToken ct)
    {
        while (DeleteStopsWrites)
        {
            Task deleted;
            lock (_sync) deleted = _deleted.Task;
            if (!DeleteStopsWrites) return;
            await deleted.WaitAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>Espera a poder seguir a mitad de fichero (a que la puerta se abra).</summary>
    public Task WaitAsync(CancellationToken ct)
    {
        Task open;
        lock (_sync) open = _open.Task;
        return open.IsCompleted ? Task.CompletedTask : open.WaitAsync(ct);
    }

    /// <summary>
    /// ¿Este rato cuenta como pausa para la velocidad media? Sí si no puede trabajar, salvo que esté
    /// terminando entre ficheros lo que tenía en curso (eso es copiar).
    /// </summary>
    public bool CountsAsPaused(bool connected, bool running)
    {
        var s = _state;
        var canWork = connected && (s & StartBit) != 0;
        var finishing = (s & HoldBit) != 0 && running && (s & StopBit) == 0;
        return !canWork && !finishing;
    }

    /// <summary>Lo que se enseña como pausado: pausa general, la suya «ya» o entre ficheros (borrar no es pausa).</summary>
    public bool ShownPaused => (_state & (PausedBit | NextFileBit)) != 0;

    /// <summary>Hay un borrado en curso en el destino.</summary>
    public bool Deleting => (_state & DeletingBit) != 0;

    /// <summary>Un borrado en curso para la escritura a mitad (no en un dispositivo que termina el fichero).</summary>
    public bool DeleteStopsWrites => (_state & (DeletingBit | StopBit)) == (DeletingBit | StopBit);

    /// <summary>Lo que se enseña como «pausando»: entre ficheros y aún terminando lo que tenía.</summary>
    public bool ShownPausing(bool running)
    {
        var s = _state;
        return (s & (PausedBit | NextFileBit)) != 0 && (s & HoldBit) != 0 && (s & StopBit) == 0 && running;
    }

    // ---- Entradas: las únicas que cambian el estado ----

    /// <summary>Pausa el destino «ya».</summary>
    public void PauseNow() => Change(() => _self = Self.Now);

    /// <summary>Pausa el destino «entre ficheros». Si ya estaba pausado «ya», sigue así.</summary>
    public void PauseAtNextFile() => Change(() => { if (_self == Self.None) _self = Self.NextFile; });

    /// <summary>Continúa el destino. Devuelve si ya puede empezar ficheros y antes no (hay que dar un empujón).</summary>
    public bool Resume() => Change(() => _self = Self.None);

    /// <summary>
    /// Empieza un borrado en el destino: se cierra la puerta (lo que se escribe termina su trozo y
    /// espera), sin contar como pausa del usuario. Borrar y escribir a la vez en un dispositivo lento
    /// es mucho más lento que uno detrás de otro, y se pisan.
    /// </summary>
    public void DeleteStarted() => Change(() =>
    {
        if (_deleting++ == 0) _deleted = NewOpen(completed: false);
    });

    /// <summary>Termina un borrado. Devuelve si ya puede empezar ficheros y antes no (hay que dar un empujón).</summary>
    public bool DeleteEnded()
    {
        TaskCompletionSource? deleted = null;
        var started = Change(() =>
        {
            _deleting = Math.Max(0, _deleting - 1);
            if (_deleting == 0) deleted = _deleted;
        });
        deleted?.TrySetResult();   // fuera del candado
        return started;
    }

    /// <summary>Un borrado en el destino deja terminar el fichero en curso en vez de pararlo a mitad.</summary>
    public void SetDeleteFinishesFile(bool finishes) => Change(() => _deleteFinishesFile = finishes);

    /// <summary>La pausa general deja terminar el fichero en curso (la del destino la elige quien pausa).</summary>
    public void SetPauseFinishesFile(bool finishes) => Change(() => _pauseFinishesFile = finishes);

    /// <summary>Pausa general del engine.</summary>
    public void EnginePaused() => Change(() => _engine = true);

    /// <summary>Fin de la pausa general: el destino vuelve a lo que tenía (pausado él, entre ficheros o en marcha).</summary>
    public bool EngineResumed() => Change(() => _engine = false);

    /// <summary>Aplica un cambio bajo el candado y despierta fuera. Devuelve si pasó a poder empezar ficheros.</summary>
    private bool Change(Action change)
    {
        TaskCompletionSource? open = null;
        CancellationTokenSource? stopped = null;
        bool started;
        lock (_sync)
        {
            var before = _state;
            change();
            var after = Compute();
            _state = after;
            var wasStopped = (before & StopBit) != 0;
            var isStopped = (after & StopBit) != 0;
            if (!wasStopped && isStopped)
            {
                _open = NewOpen(completed: false);
                stopped = _stopped;
            }
            else if (wasStopped && !isStopped)
            {
                // El anterior ya está cancelado; no se libera porque aún puede haber esperas enlazadas a él.
                _stopped = new CancellationTokenSource();
                open = _open;
            }
            started = (before & StartBit) == 0 && (after & StartBit) != 0;
        }
        stopped?.Cancel();
        open?.TrySetResult();
        return started;
    }

    private int Compute()
    {
        var state = 0;
        // La pausa general termina el fichero en curso si así se configuró; la suya «ya», nunca.
        var engineHolds = _engine && _pauseFinishesFile && _self != Self.Now;
        if (_engine || _self == Self.Now) state |= PausedBit;
        if ((_engine && !engineHolds) || _self == Self.Now) state |= StopBit;
        if (engineHolds || _self == Self.NextFile) state |= HoldBit;
        if (_deleting > 0)
        {
            state |= DeletingBit;
            state |= _deleteFinishesFile ? HoldBit : StopBit;
        }
        if (!_engine && _self == Self.None && _deleting == 0) state |= StartBit;
        if (_self != Self.None) state |= ByItselfBit;
        if (_self == Self.NextFile) state |= NextFileBit;
        return state;
    }

    private static TaskCompletionSource NewOpen(bool completed)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (completed) tcs.SetResult();
        return tcs;
    }
}
