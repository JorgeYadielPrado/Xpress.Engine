namespace Xpress.Engine.Copy;

/// <summary>
/// La fachada del motor de copia como interfaz: para que una app dependa de ella (y la simule en
/// sus pruebas) en lugar de la clase. La implementa <see cref="CopyEngine"/>, con los mismos miembros
/// (lo vigila un test).
/// </summary>
public interface ICopyEngine : IAsyncDisposable
{
    // ── Configuración ──

    /// <summary>Las opciones con las que se creó.</summary>
    EngineOptions Options { get; }

    /// <summary>Idioma de los textos del engine; null es inglés. Se cambia en caliente.</summary>
    System.Globalization.CultureInfo? Culture { get; set; }

    /// <summary>El mensaje de una excepción en el idioma actual, por su código si es del engine.</summary>
    string Describe(Exception error);

    /// <inheritdoc cref="CopyEngine.Describe(CopyEvent)"/>
    string Describe(CopyEvent e);

    /// <summary>La memoria: nivel, valores efectivos y ajustes en marcha.</summary>
    EngineMemory Memory { get; }

    /// <summary>Los lectores de origen, uno por volumen: <c>Readers[volumen]</c>.</summary>
    EngineReaders Readers { get; }

    // ── Eventos y estado ──

    /// <summary>Eventos del engine hasta que se cierra.</summary>
    IAsyncEnumerable<CopyEvent> Events { get; }

    /// <summary>Eventos hasta que se cancela <paramref name="ct"/>.</summary>
    IAsyncEnumerable<CopyEvent> SubscribeEvents(CancellationToken ct = default);

    /// <summary>Una foto del estado para la interfaz.</summary>
    EngineSnapshot GetSnapshot();

    /// <summary>Los destinos registrados.</summary>
    IReadOnlyList<Target> Targets { get; }

    // ── Destinos y copias ──

    /// <summary>Registra una carpeta como destino (o devuelve el que reconoce).</summary>
    Target AddTarget(string root, TargetConfig? config = null, DeviceIdentity? identity = null);

    /// <summary>Registra un destino que se escribe con su propio driver (o devuelve el que reconoce).</summary>
    Target AddTarget(ITargetDriver driver, TargetConfig? config = null, DeviceIdentity? identity = null);

    /// <summary>Copia una ruta a unas carpetas destino, con todo por defecto.</summary>
    CopyJob Copy(string path, IEnumerable<string> to, CopyOptions? options = null);

    /// <summary>Copia unas rutas a unos destinos.</summary>
    CopyJob Copy(IEnumerable<string> paths, IEnumerable<Target> to, CopyOptions? options = null);

    /// <summary>Copia a otros destinos lo entregado a uno («Clonar lista»).</summary>
    CopyJob Clone(Target from, IEnumerable<Target> to, CopyOptions? options = null);

    /// <summary>Calcula qué haría una sincronización, sin tocar nada.</summary>
    IReadOnlyList<SyncPlan> PlanSync(IEnumerable<string> paths, IEnumerable<Target> to, CopyOptions options);

    /// <summary>Calcula qué quitaría «quitar tirando», sin tocar nada.</summary>
    IReadOnlyList<RemovalPlan> PlanRemoval(IEnumerable<string> paths, IEnumerable<Target> from, CopyOptions options);

    // ── Pausa ──

    /// <summary>Pausa general.</summary>
    bool IsPaused { get; }

    /// <summary>Pausa todo el trabajo.</summary>
    void Pause();

    /// <summary>Continúa lo que pausó <see cref="Pause"/>.</summary>
    void Resume();

    // ── Diario ──

    /// <summary>Lo necesario para continuar la sesión, o null si no queda nada.</summary>
    JournalSession? GetJournal();

    /// <summary>Continúa una sesión de un diario.</summary>
    CopyJob? Restore(JournalSession session, CopyOptions? options = null);
}
