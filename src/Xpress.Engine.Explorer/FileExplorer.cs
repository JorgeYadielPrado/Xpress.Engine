using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Changes;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;
using Xpress.Engine.Explorer.Tools;
using Xpress.Engine.Explorer.Views;
using Xpress.Engine.Observer;

namespace Xpress.Engine.Explorer;

/// <summary>
/// Un explorador de archivos sin interfaz: ve cualquier disco del equipo, en tantos paneles como se quiera. Lo que el motor esté
/// copiando se ve encima, sin pedirlo. Todas las rutas son completas.
/// </summary>
internal sealed class FileExplorer : IAsyncDisposable
{
    private readonly DeviceTable _devices;
    private readonly CopyWatch _watch;
    private readonly Observations? _observations;
    private readonly OutsideWatch? _outside;
    private readonly AheadReader _ahead;
    private readonly FolderReader _reader;
    private readonly Finder _finder;
    private readonly Learner _learner;
    private readonly Namer _namer;
    private readonly Deleter _deleter;
    private readonly PastePlanner _planner;
    private readonly Paster _paster;
    private readonly DropRemover _remover;
    private readonly CopySender _sender;
    private readonly OperationList _operations = new();

    public FileExplorer(CopyEngine engine, ExplorerOptions? options = null)
        : this(engine, options ??= new ExplorerOptions(), new DeviceTable(engine.VolumeOf, root => new LocalDisk(root, new LocalEditor(root, engine.TreeAt(root)!), engine.SpaceOf), options)) { }

    internal FileExplorer(CopyEngine engine, ExplorerOptions options, DeviceTable devices)
    {
        _devices = devices;
        _watch = new CopyWatch(engine, devices);
        if (options.WatchOutside)
        {
            var observer = new DiskObserver(new ObserverOptions { Ignores = name => Paths.IsEngineFile(name) || FilePath.IsSidecar(name) });
            _observations = new Observations(engine, devices, observer);
            _outside = new OutsideWatch(engine, devices, observer, _watch, new OutsideHistory(engine, devices, options));
            devices.IsWatched = _observations.Covers;
            _watch.TargetsChanged = _observations.LookAgain;
        }
        var (copies, guard, walker) = (new CopyView(engine), new CopyGuard(engine), new Walker(devices));
        _finder = new Finder(devices, copies, _watch, walker);
        _learner = new Learner(devices, copies, walker);
        _ahead = new AheadReader(devices, _learner);
        _reader = new FolderReader(devices, copies, _watch, _ahead);
        _namer = new Namer(devices, copies, guard);
        _deleter = new Deleter(devices, guard, options.RecycleBin is { } bin ? bin.Recycle : null);
        _planner = new PastePlanner(devices, copies);
        _sender = new CopySender(engine, options.TargetFor);
        _paster = new Paster(devices, guard, _sender, new ApartSender(engine, devices, guard), _planner);
        _remover = new DropRemover(engine, devices, guard, _deleter);
        Tools = new FileTools(new BatchRenamer(devices, guard), new FolderComparer(devices), new Syncer(_deleter, _paster), new DuplicateFinder(devices, walker), new Checksummer(devices, walker))
        {
            Add = _operations.Add,
        };
    }

    /// <summary>Renombrar muchos, comparar e igualar carpetas, repetidos y sumas.</summary>
    public FileTools Tools { get; }

    /// <summary>
    /// Un aparato que el sistema no enseña como un disco (un celular), por su dirección. Desde ya se mira y se cambia como cualquier otro. Si
    /// vuelve con otra conexión, se conecta otra vez.
    /// </summary>
    /// <param name="driver">Con quién se escribe en él. Sin él no se puede pegar ahí, salvo que ya sea un destino del motor.</param>
    public void Connect(string root, IFileDevice device, ITargetDriver? driver = null, DeviceType type = DeviceType.Phone)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (driver is not null)
        {
            _sender.Connect(root, driver);
        }

        _devices.Connect(root, device, type);
    }

    /// <summary>Un panel nuevo en esa carpeta. No la lee hasta que se le pide.</summary>
    public Panel OpenPanel(string folder) => new(_reader, folder, ObserveAsync);

    /// <summary>
    /// Que lo que otros programas cambien en una carpeta salga en <see cref="ReadChangesAsync"/>, hasta que se suelte: para quien lleva sus paneles él.
    /// Se pide antes de leerla. Null si no se puede, o ya se observa con todo su disco.
    /// </summary>
    public Task<IDisposable?> ObserveAsync(string folder) => _observations is { } observations ? observations.OpenAsync(FilePath.Full(folder)) : Task.FromResult<IDisposable?>(null);

    /// <summary>
    /// Lo que hay en una carpeta y lo que va a llegar a ella. Una que aún no existe se puede abrir si se copia algo dentro.
    /// </summary>
    /// <exception cref="ArgumentException">La ruta no es completa.</exception>
    /// <exception cref="DirectoryNotFoundException">La carpeta no existe.</exception>
    /// <exception cref="InvalidOperationException">Su disco no está conectado.</exception>
    /// <exception cref="IOException">Su disco no contesta.</exception>
    public Task<Listing> ListAsync(string folder, ViewOptions? options = null) => _reader.ListAsync(folder, options ?? new ViewOptions());

    /// <summary>
    /// Lo que se sabe de una carpeta, al momento y sin mirar el disco: para enseñar algo mientras <see cref="ListAsync"/> lee. Null si nada.
    /// </summary>
    public Task<Listing?> RememberedAsync(string folder, ViewOptions? options = null) => _reader.RememberedAsync(folder, options ?? new ViewOptions());

    /// <summary>La carpeta que contiene a otra. Null en lo más alto: por encima de un celular no hay carpetas.</summary>
    public string? ParentOf(string path) => _reader.Above(FilePath.Full(path));

    /// <summary>Un fichero o una carpeta, como sale en su listado, también si está oculto. Null si no está ni va a llegar.</summary>
    public Task<Entry?> LookAsync(string path) => _reader.LookAsync(path);

    /// <summary>
    /// Busca por nombre en una carpeta y las de dentro, también lo que aún no ha llegado. Tarda lo que tarde en recorrerse: se puede cancelar.
    /// </summary>
    public Task<Found> SearchAsync(string query, string folder, SearchOptions? options = null, CancellationToken cancel = default) =>
        _finder.SearchAsync(query, folder, options ?? new SearchOptions(), cancel);

    /// <summary>Todos los ficheros de una carpeta y las de dentro en una sola lista (hasta 100.000), también lo que aún no ha llegado.</summary>
    public Task<Found> FlattenAsync(string folder, ViewOptions? options = null, CancellationToken cancel = default) => _finder.FlattenAsync(folder, options ?? new ViewOptions(), cancel);

    /// <summary>Cuántos ficheros hay en unas cosas y cuánto ocupan, con todo lo de dentro. Tarda lo que tarde en recorrerse: se puede cancelar.</summary>
    /// <param name="progress">Cómo va la cuenta, para verla crecer.</param>
    public Task<Measured> MeasureAsync(IReadOnlyList<string> paths, IProgress<Measured>? progress = null, CancellationToken cancel = default) =>
        _finder.MeasureAsync(Requested.Outermost(paths), progress, cancel);

    /// <summary>
    /// Lee por adelantado una carpeta y las de dentro, por detrás: después se entra en ellas al momento y se sabe cuánto ocupan sin entrar.
    /// Las que ya se conocen no se leen otra vez. Lo que se lee sin pedirlo lo dice <see cref="DiskView.Ahead"/>.
    /// </summary>
    /// <param name="levels">Cuántas por debajo de esa. Por defecto, todas.</param>
    public Operation Learn(string folder, int levels = int.MaxValue) => _operations.Add(_learner.Start(folder, levels));

    /// <summary>
    /// Cambia cómo se mira un tipo de dispositivo: todos los de ese tipo, en todos los paneles. Vuelve cuando lo que se leía por adelantado con el
    /// ajuste de antes ya paró.
    /// </summary>
    public Task SetViewAsync(DeviceType type, DiskView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var changed = _devices.SetView(type, view);
        _observations?.LookAgain();   // en virtual no se observa
        return Task.WhenAll(changed.Select(_ahead.RestartAsync));
    }

    /// <summary>
    /// Si del dispositivo de esa ruta se lee algo por adelantado. Cuánto, lo dice su tipo; si su tipo no lee nada, la raíz. Empieza ya, aunque
    /// nadie lo haya abierto.
    /// </summary>
    /// <param name="reads">Null, lo que diga su tipo.</param>
    public Task SetAheadAsync(string path, bool? reads)
    {
        var device = _devices.Of(FilePath.Full(path));
        _devices.SetAhead(device, reads);
        _observations?.LookAgain();
        return _ahead.RestartAsync(device);
    }

    /// <summary>Cómo va lo que se lee por adelantado, sin preguntar nada al disco ni al sistema. Null si aún no se usa.</summary>
    public AheadState? AheadOf(string path) => _devices.InUse(FilePath.Full(path)) is { } device ? _ahead.StateOf(device) : null;

    /// <summary>El dispositivo de una ruta: su raíz y de qué tipo se mira.</summary>
    public (string Root, DeviceType Type) DeviceOf(string path) => _devices.Of(FilePath.Full(path)) is var device ? (device.Root, device.Type) : default;

    public DiskView ViewOf(string path) => _devices.Of(FilePath.Full(path)).View;

    /// <summary>
    /// Las carpetas que van cambiando, desde ya: lo que se pega en un panel se refresca en otro que mire lo mismo. Una que cambia muchas
    /// veces seguidas sale una. También lo que cambien otros programas donde se observa (<see cref="ExplorerOptions.WatchOutside"/>): las carpetas
    /// abiertas en un panel y los destinos del motor. Termina al cerrar el explorador.
    /// </summary>
    public IAsyncEnumerable<string> ReadChangesAsync(CancellationToken cancel = default) => _devices.News.ListenAsync(cancel);

    /// <summary>Crea una carpeta dentro de otra. Contesta su ruta.</summary>
    /// <exception cref="IOException">Ya hay algo con ese nombre.</exception>
    public Task<string> CreateFolderAsync(string parent, string name) => _namer.CreateFolderAsync(parent, name);

    /// <summary>Deja al lado de algo un txt vacío con su nombre. Contesta su ruta. Si ya hay uno, no lo toca. En un celular no se puede.</summary>
    public Task<string> CreateNoteAsync(string path) => _namer.CreateNoteAsync(path);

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

    /// <summary>
    /// Quitar tirando: con lo mismo que se tiraría (rutas y opciones), lo que se quitaría de cada destino. Para enseñarlo antes, porque borrar no se deshace.
    /// </summary>
    public Task<IReadOnlyList<RemovalPlan>> PlanRemovalAsync(IReadOnlyList<string> paths, IReadOnlyList<CopyTarget> from, CopyOptions? options = null, CancellationToken cancel = default) =>
        _remover.PlanAsync(paths, from, options ?? new CopyOptions(), cancel);

    /// <summary>Quita lo que dice el plan, y las carpetas de la tirada que queden vacías. Lo que aún iba en camino se cancela antes.</summary>
    /// <exception cref="InvalidOperationException">De algún destino no se puede quitar nada (<see cref="RemovalPlan.Problem"/>).</exception>
    public Operation Remove(IReadOnlyList<RemovalPlan> plans) => _operations.Add(_remover.Start(plans));

    /// <summary>Lo que se está haciendo por detrás o espera su turno, de todos los paneles, en el orden en que se pidió.</summary>
    public IReadOnlyList<Operation> Operations => _operations.Open;

    /// <summary>Para lo que se esté haciendo por detrás y espera a que pare. El motor sigue: es de quien lo creó.</summary>
    public async ValueTask DisposeAsync()
    {
        await _operations.CloseAsync().ConfigureAwait(false);
        await _ahead.DisposeAsync().ConfigureAwait(false);
        if (_outside is not null)
        {
            await _outside.DisposeAsync().ConfigureAwait(false);
        }

        if (_observations is not null)
        {
            await _observations.DisposeAsync().ConfigureAwait(false);
        }

        await _watch.DisposeAsync().ConfigureAwait(false);
        _devices.News.Close();
    }
}
