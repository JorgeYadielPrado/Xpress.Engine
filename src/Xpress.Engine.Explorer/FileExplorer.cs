using Xpress.Engine.Copy.Next;
using Xpress.Engine.Explorer.Changes;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;
using Xpress.Engine.Explorer.Views;

namespace Xpress.Engine.Explorer;

/// <summary>
/// Un explorador de archivos sin interfaz: ve cualquier disco del equipo, en tantos paneles como se quiera. Lo que el motor esté
/// copiando se ve encima, sin pedirlo. Todas las rutas son completas.
/// </summary>
internal sealed class FileExplorer : IAsyncDisposable
{
    private readonly FolderReader _reader;
    private readonly Namer _namer;
    private readonly Deleter _deleter;
    private readonly PastePlanner _planner;
    private readonly Paster _paster;
    private readonly OperationList _operations = new();

    public FileExplorer(CopyEngine engine, ExplorerOptions? options = null)
        : this(engine, options ??= new ExplorerOptions(), new DeviceTable(engine.VolumeOf, root => new LocalDisk(root, new LocalEditor(root, engine.TreeAt(root)!)), options.AnswerLimit)) { }

    internal FileExplorer(CopyEngine engine, ExplorerOptions options, DeviceTable devices)
    {
        var (copies, guard) = (new CopyView(engine), new CopyGuard(engine));
        _planner = new PastePlanner(devices, copies);
        _reader = new FolderReader(devices, copies);
        _namer = new Namer(devices, copies, guard);
        _deleter = new Deleter(devices, guard, options.RecycleBin is { } bin ? bin.Recycle : null);
        _paster = new Paster(devices, guard, new CopySender(engine, options.TargetFor), _planner);
    }

    /// <summary>Un panel nuevo en esa carpeta. No la lee hasta que se le pide.</summary>
    public Panel OpenPanel(string folder) => new(_reader, folder);

    /// <summary>
    /// Lo que hay en una carpeta y lo que va a llegar a ella. Una que aún no existe se puede abrir si se copia algo dentro.
    /// </summary>
    /// <exception cref="ArgumentException">La ruta no es completa.</exception>
    /// <exception cref="DirectoryNotFoundException">La carpeta no existe.</exception>
    /// <exception cref="InvalidOperationException">Su disco no está conectado.</exception>
    /// <exception cref="IOException">Su disco no contesta.</exception>
    public Task<Listing> ListAsync(string folder, ViewOptions? options = null) => _reader.ListAsync(folder, options ?? new ViewOptions());

    /// <summary>
    /// Busca por nombre en una carpeta y las de dentro, también lo que aún no ha llegado. Tarda lo que tarde en recorrerse: se puede cancelar.
    /// </summary>
    /// <param name="limit">Cuántos como mucho (hasta 5.000).</param>
    public Task<Found> SearchAsync(string query, string folder, int limit = 500, bool hidden = false, CancellationToken cancel = default) =>
        _reader.SearchAsync(query, folder, limit, hidden, cancel);

    /// <summary>Crea una carpeta dentro de otra. Contesta su ruta.</summary>
    /// <exception cref="IOException">Ya hay algo con ese nombre.</exception>
    public Task<string> CreateFolderAsync(string parent, string name) => _namer.CreateFolderAsync(parent, name);

    /// <summary>Cambia el nombre de un fichero o una carpeta. Contesta su ruta nueva. Lo que el motor entregó ahí sigue contando.</summary>
    /// <exception cref="IOException">Ya hay algo con ese nombre, o ya no está.</exception>
    /// <exception cref="InvalidOperationException">Se está copiando, o es la carpeta de un destino.</exception>
    public Task<string> RenameAsync(string path, string name) => _namer.RenameAsync(path, name);

    /// <summary>
    /// Borra ficheros y carpetas por detrás: vuelve al momento. Si algo de lo pedido se está copiando no borra nada de ese disco, y lo dice.
    /// Con el motor copiando a ese disco, la escritura espera a que acabe, sin cortar ningún fichero.
    /// </summary>
    public Operation Delete(IReadOnlyList<string> paths, DeleteOptions? options = null) => _operations.Add(_deleter.Start(paths, options ?? new DeleteOptions()));

    /// <summary>Copia o mueve ficheros y carpetas a otra, por detrás: vuelve al momento. En su misma carpeta, los duplica.</summary>
    /// <exception cref="ArgumentException">Una carpeta dentro de sí misma, o un disco entero.</exception>
    public Operation Paste(IReadOnlyList<string> paths, string folder, PasteOptions? options = null) => Paste(paths, [folder], options);

    /// <summary>Lo mismo a varias carpetas a la vez, aunque sean de discos distintos: se lee una sola vez y uno lento no frena a los demás.</summary>
    public Operation Paste(IReadOnlyList<string> paths, IReadOnlyList<string> folders, PasteOptions? options = null) =>
        _operations.Add(_paster.Start(paths, folders, options ?? new PasteOptions()));

    /// <summary>De lo que se quiere pegar, lo que ya tiene allí a otro con su nombre: para preguntar antes qué se hace.</summary>
    public Task<IReadOnlyList<Clash>> ClashesAsync(IReadOnlyList<string> paths, string folder) => _planner.ClashesAsync(Requested.Outermost(paths), FilePath.Full(folder));

    /// <summary>Lo que se está haciendo por detrás o espera su turno, de todos los paneles, en el orden en que se pidió.</summary>
    public IReadOnlyList<Operation> Operations => _operations.Open;

    /// <summary>Para lo que se esté haciendo por detrás y espera a que pare. El motor sigue: es de quien lo creó.</summary>
    public async ValueTask DisposeAsync() => await _operations.CloseAsync().ConfigureAwait(false);
}
