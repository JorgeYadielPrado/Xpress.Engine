namespace Xpress.Engine.Copy;

/// <summary>
/// El explorador de un destino (<see cref="Target.Explorer"/>): lo que hay en el dispositivo, con el
/// estado de cada fichero para el engine, y lo que se puede hacer con ello. También su índice: cuánto
/// se recorre por adelantado para enseñarlo al instante.
/// </summary>
public sealed class TargetExplorer
{
    private readonly Target _target;

    internal TargetExplorer(Target target) => _target = target;

    /// <summary>
    /// Profundidad de indexado efectiva. Empieza en <see cref="TargetConfig.IndexDepth"/>; se cambia
    /// en caliente con <see cref="SetIndexDepth"/> y el índice se rehace con la nueva.
    /// </summary>
    public IndexDepth IndexDepth => _target.IndexDepth;

    /// <summary>Carpetas que el recorrido de fondo no indexa (<see cref="TargetConfig.IndexSkip"/>); se cambian con <see cref="SetIndexSkip"/>.</summary>
    public IReadOnlyList<string> IndexSkip => _target.IndexSkip;

    /// <summary>¿El explorador oculta las carpetas que no se indexan? (<see cref="TargetConfig.HideIndexSkip"/>).</summary>
    public bool HideIndexSkip => _target.HideIndexSkip;

    /// <summary>¿Se explora desde la memoria, sin tocar el dispositivo? (<see cref="TargetConfig.VirtualExplorer"/>).</summary>
    public bool IsVirtual => _target.VirtualExplorer;

    /// <summary>Activa o quita el explorador virtual y rehace el índice si cambia, sin tocar la copia.</summary>
    public void SetVirtual(bool on) => _target.Engine.Explorer.SetVirtualExplorer(_target, on);

    /// <summary>Cambia las carpetas que no se indexan y rehace el índice si cambian, sin tocar la copia.</summary>
    public void SetIndexSkip(IReadOnlyList<string> folders) => _target.Engine.Explorer.SetIndexSkip(_target, folders);

    /// <summary>
    /// Cómo va el indexado de este dispositivo, o null si no indexa o aún no se ha creado.
    /// No lee el disco.
    /// </summary>
    public IndexInfo? Index => _target.Engine.Explorer.IndexOf(_target)?.State;

    /// <summary>Cambia la profundidad de indexado y rehace el índice, sin tocar la copia en curso.</summary>
    public void SetIndexDepth(IndexDepth depth) => _target.Engine.Explorer.SetIndexDepth(_target, depth);

    /// <summary>
    /// Lo que hay en una carpeta del dispositivo (<paramref name="folder"/> dentro de él; "" es la
    /// raíz), con el estado de cada fichero para el engine: entregado, copiándose, en cola, fallido o
    /// a medias. Incluye lo que está en cola y aún no existe. Hace E/S: fuera del hilo de la interfaz.
    /// </summary>
    /// <exception cref="InvalidOperationException">El dispositivo no está conectado.</exception>
    /// <exception cref="ArgumentException">La ruta sale del dispositivo.</exception>
    /// <remarks>Con <c>showSkipped</c> enseña también las carpetas que <see cref="HideIndexSkip"/> oculta.</remarks>
    public FolderListing Browse(string folder = "", bool showSkipped = false) => _target.Engine.Explorer.Browse(_target, folder, showSkipped);

    /// <summary>
    /// Busca por nombre en <paramref name="folder"/> y todo lo que cuelga de ella: cada palabra de
    /// <paramref name="query"/> tiene que estar en el nombre, sin importar mayúsculas ni tildes.
    /// Incluye carpetas, y lo que está en cola aunque aún no exista. Para en <paramref name="limit"/>
    /// resultados. Recorre el dispositivo: fuera del hilo de la interfaz y cancelable.
    /// </summary>
    /// <remarks>Con <c>showSkipped</c> busca también dentro de las carpetas que <see cref="HideIndexSkip"/> oculta.</remarks>
    public SearchResult Search(string query, string folder = "", int limit = 500, CancellationToken cancellationToken = default, bool showSkipped = false) =>
        _target.Engine.Explorer.Search(_target, query, folder, limit, cancellationToken, showSkipped);

    /// <summary>
    /// Empieza a vigilar una carpeta del dispositivo (sin sus subcarpetas): su <see cref="FolderWatch.Version"/>
    /// sube con cada cambio, también los hechos fuera de la app. Hay que liberarla al dejar de mirarla.
    /// </summary>
    public FolderWatch Watch(string folder = "") => _target.Engine.Explorer.Watch(_target, folder);

    /// <summary>Crea la carpeta <paramref name="name"/> dentro de <paramref name="folder"/>. Devuelve su ruta dentro del destino.</summary>
    public string CreateFolder(string folder, string name) => _target.Engine.Explorer.CreateFolder(_target, folder, name);

    /// <summary>
    /// Renombra un fichero o carpeta del destino (no la raíz). Lo entregado dentro sigue contando
    /// como entregado con la ruta nueva. Se niega si algo de ahí se está copiando o espera turno.
    /// </summary>
    public string Rename(string path, string newName) => _target.Engine.Explorer.Rename(_target, path, newName);

    /// <summary>
    /// Borra ficheros o carpetas enteras del destino (no la raíz). Se niega, sin borrar nada, si
    /// algo de ahí se está copiando o espera turno. Lo borrado deja de contar como entregado (una
    /// tirada nueva lo vuelve a copiar) y va al historial del día como <see cref="HistoryEvent.Deleted"/>.
    /// <para><paramref name="progress"/> recibe cómo va tras cada fichero (en un dispositivo lento,
    /// borrar mucho tarda): primero cuenta lo que hay y luego borra.</para>
    /// <para>Las carpetas que contenían lo borrado y se quedan vacías (o solo con ocultos o de sistema:
    /// .DS_Store, Thumbs.db, los «._» de macOS) también se quitan, hacia arriba hasta la raíz, salvo
    /// <paramref name="keep"/> (la carpeta abierta en el explorador) y las que la contienen, y nunca
    /// una donde se esté copiando.</para>
    /// <para>Con <paramref name="cancellationToken"/> se para entre un fichero y el siguiente: lo ya
    /// borrado se queda borrado (y deja de contar) y el resultado sale con <c>Cancelled</c>.</para>
    /// </summary>
    public DeleteResult Delete(IEnumerable<string> paths, IProgress<DeleteProgress>? progress = null, string? keep = null, CancellationToken cancellationToken = default) =>
        _target.Engine.Explorer.Delete(_target, paths, progress, keep, cancellationToken);

    /// <summary>
    /// Quita lo que dice <paramref name="plan"/> (de <see cref="CopyEngine.PlanRemoval"/>). Primero saca
    /// de la lista de trabajo todo lo tirado que esté en ella, sea cual sea su estado (lo que se copia se
    /// cancela y se espera a que la cancelación sea real); después borra del disco lo que es el mismo
    /// fichero, con las reglas de <see cref="Delete"/>: lo quitado deja de contar como entregado y va al
    /// historial. Por último quita las carpetas de la tirada que se quedaron vacías.
    /// </summary>
    public Task<DeleteResult> RemoveDroppedAsync(RemovalPlan plan, IProgress<DeleteProgress>? progress = null, CancellationToken cancellationToken = default) =>
        _target.Engine.RemoveDroppedAsync(_target, plan, progress, cancellationToken);

    /// <summary>Oculta o enseña en el explorador las carpetas que no se indexan; no rehace el índice.</summary>
    public void SetHideIndexSkip(bool on) => _target.HideIndexSkip = on;
}
