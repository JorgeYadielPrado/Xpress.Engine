namespace Xpress.Engine.Copy;

/// <summary>
/// Los lectores de un engine (<see cref="CopyEngine.Readers"/>). Un lector es temporal: existe mientras
/// hay algo que leer de su volumen. Sus ajustes (pausa, lecturas a la vez, ayudantes) son de la sesión y
/// siguen aunque se quede sin trabajo.
/// </summary>
public sealed class EngineReaders
{
    private readonly CopyEngine _engine;

    internal EngineReaders(CopyEngine engine) => _engine = engine;

    /// <summary>El lector de <paramref name="volume"/> (como sale en <see cref="ReaderSnapshot"/>).</summary>
    public ReaderControl this[string volume]
    {
        get
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(volume);
            return new ReaderControl(_engine, volume);
        }
    }
}

/// <summary>Lo que se puede hacer con el lector de un volumen (<c>engine.Readers[volumen]</c>).</summary>
public sealed class ReaderControl
{
    private readonly CopyEngine _engine;

    internal ReaderControl(CopyEngine engine, string volume)
    {
        _engine = engine;
        Volume = volume;
    }

    /// <summary>El volumen de origen de este lector.</summary>
    public string Volume { get; }

    /// <summary>
    /// Pausa el lector: no empieza a leer ningún fichero nuevo. Lo que ya lee termina y los destinos
    /// escriben lo que tienen; los demás lectores siguen. La pausa es de la sesión: sigue aunque el
    /// lector se quede sin trabajo o se cambie de disco. Devuelve si cambió algo (false si ya estaba pausado).
    /// </summary>
    public bool Pause() => _engine.PauseReader(Volume);

    /// <summary>Continúa el lector. Devuelve si cambió algo (false si no estaba pausado).</summary>
    public bool Resume() => _engine.ResumeReader(Volume);

    /// <summary>
    /// Cancela todo lo pendiente que se lee de este volumen (en cola, leyéndose o esperando un
    /// reintento), para todos sus destinos. Los demás lectores y lo ya copiado siguen igual. Devuelve
    /// cuántas transferencias canceló.
    /// </summary>
    public int Cancel() => _engine.CancelReader(Volume);

    /// <summary>
    /// Cuántos ficheros lee a la vez (1 a 5), de su disco y de cada ayudante. Las lecturas de más solo
    /// entran para destinos desatendidos. Devuelve el valor puesto.
    /// </summary>
    public int SetParallel(int parallel) => _engine.SetReaderParallel(Volume, parallel);

    /// <summary>
    /// Pasa todo lo pendiente a leerse de <paramref name="toFolder"/>, otro disco con la misma
    /// información. Antes comprueba que cada fichero pendiente está allí con el mismo tamaño, en la
    /// misma ruta relativa (la carpeta equivalente se deduce sola); si falta algo, no cambia nada.
    /// <para>Lo que esté leyendo en ese momento termina de leerse del disco viejo; si falla, se reintenta
    /// desde el nuevo. Al acabar ese fichero, el disco viejo queda libre.</para>
    /// </summary>
    public SourceSwitchResult SwitchTo(string toFolder) => _engine.SwitchSource(Volume, toFolder);

    /// <summary>
    /// Añade un ayudante: otro disco con (parte de) la misma información en <paramref name="folder"/>.
    /// La carpeta equivalente se busca sola. Basta con que tenga algo de lo pendiente: solo lee lo que
    /// tiene igual.
    /// </summary>
    public ReaderHelperResult AddHelper(string folder) => _engine.AddReaderHelper(Volume, folder);

    /// <summary>Quita el ayudante de <paramref name="folder"/> (o de su disco).</summary>
    public bool RemoveHelper(string folder) => _engine.RemoveReaderHelper(Volume, folder);
}
