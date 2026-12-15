namespace Xpress.Engine.Copy;

/// <summary>
/// La lista de trabajo de un destino (<see cref="Target.WorkList"/>): lo que copia, lo que espera, lo
/// fallido, lo que no cabe («No caben») y lo entregado en la sesión, y cómo cambiarla. Cada fichero
/// se identifica por el id de su transferencia (<see cref="WorkItem.Id"/>).
/// </summary>
public sealed class TargetWorkList
{
    private readonly Target _target;

    internal TargetWorkList(Target target) => _target = target;

    /// <summary>
    /// «Copiar ficheros con errores» (como el Copier): vuelve a poner en cola todo lo que falló
    /// hacia este destino en la sesión, también por un error definitivo (por ejemplo, si ya hay
    /// espacio).
    /// </summary>
    public void RetryFailed() => _target.Engine.RetryFailedManually(_target);

    /// <summary>
    /// La lista de trabajo de este destino: lo que copia, lo que espera (en el orden en que se copiará),
    /// lo fallido, lo que no cabe («No caben», <see cref="GetNoRoom"/>) y lo entregado en la sesión.
    /// </summary>
    public IReadOnlyList<WorkItem> GetItems() => _target.Engine.GetWork(_target);

    /// <summary>Cuántos ficheros tiene su lista de trabajo (<see cref="GetItems"/>), sin armarla.</summary>
    public int Count => _target.Engine.WorkCount(_target);

    /// <summary>Cancela un fichero de la lista de trabajo. Devuelve si estaba vivo.</summary>
    public bool Cancel(long transferId) => _target.Engine.CancelFile(_target, transferId);

    /// <summary>
    /// Quita ficheros de la lista de trabajo. Lo que espera o se copia se cancela y no queda como
    /// cancelado; lo fallido ya no se reintenta (ni al reconectar ni con <see cref="RetryFailed"/>);
    /// lo cancelado se olvida; lo que no cabe sale de «No caben». Lo entregado no se quita así: se borra
    /// del dispositivo con <see cref="TargetExplorer.Delete"/>. Los contadores de la sesión no cambian. Devuelve cuántos quitó.
    /// </summary>
    public int Remove(IEnumerable<long> transferIds) => _target.Engine.RemoveFromWork(_target, transferIds);

    /// <summary>
    /// «No caben»: lo que no cupo en el espacio libre de este destino al encolarlo, en el orden en que
    /// llegó. No son fallos ni cuentan en sus contadores. Cada tirada corta en orden: desde el primer
    /// fichero que no cabe, ese y lo que lo sigue va aquí (una serie no se salta capítulos).
    /// </summary>
    public IReadOnlyList<NoRoomItem> GetNoRoom() => _target.Engine.GetNoRoom(_target);

    /// <summary>
    /// «Encolar otra vez»: saca de «No caben» esos ficheros (todos si <paramref name="ids"/> es null) y
    /// los vuelve a planificar hacia este destino, con sus mismas rutas y en orden. Lo que siga sin caber
    /// vuelve a la lista. Se copia siempre (si venían de mover, su origen ya se quedó donde estaba). No
    /// bloquea. Devuelve el trabajo con lo re-encolado, o null si no había nada.
    /// </summary>
    public CopyJob? RequeueNoRoom(IEnumerable<long>? ids = null) => _target.Engine.RequeueNoRoom(_target, ids);

    /// <summary>Vacía «No caben». Devuelve cuántos había.</summary>
    public int ClearNoRoom() => _target.Engine.ClearNoRoom(_target);

    /// <summary>
    /// Copia primero un fichero que espera. Aislado: pasa al principio de su cola. Compartido: su lector
    /// lo lee antes que lo demás en cuanto este destino tenga sitio. Devuelve si se pudo (no si ya se copia).
    /// </summary>
    public bool CopyFirst(long transferId) => _target.Engine.CopyFirst(_target, transferId);
}
