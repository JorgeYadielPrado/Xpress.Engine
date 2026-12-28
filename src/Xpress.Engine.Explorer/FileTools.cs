using Xpress.Engine.Explorer.Changes;
using Xpress.Engine.Explorer.Tools;
using Xpress.Engine.Explorer.Views;

namespace Xpress.Engine.Explorer;

/// <summary>
/// Las herramientas para manejar muchos archivos a la vez. Lo que cambia algo se enseña antes de hacerlo, y luego es una <see cref="Operation"/> como
/// las demás; lo que solo lee tarda lo que tarde el disco, dice cómo va y se puede cancelar.
/// </summary>
internal sealed class FileTools
{
    private readonly BatchRenamer _renamer;
    private readonly FolderComparer _comparer;
    private readonly Syncer _syncer;
    private readonly DuplicateFinder _duplicates;
    private readonly Checksummer _checksums;

    internal FileTools(BatchRenamer renamer, FolderComparer comparer, Syncer syncer, DuplicateFinder duplicates, Checksummer checksums) =>
        (_renamer, _comparer, _syncer, _duplicates, _checksums) = (renamer, comparer, syncer, duplicates, checksums);

    internal required Func<Operation, Operation> Add { private get; init; }

    /// <summary>Si un nombre es de los que se piden: unas palabras, o un patrón («*.mkv; *.avi | *muestra*»). Para seleccionar.</summary>
    public static bool IsMatch(string name, string pattern) => new NameFilter(pattern).Matches(name);

    /// <summary>Cómo quedarían los nombres, en el orden dado, y cuáles no se puede y por qué. No cambia nada.</summary>
    /// <exception cref="ArgumentException">La regla no se entiende.</exception>
    public Task<IReadOnlyList<RenameStep>> PreviewRenameAsync(IReadOnlyList<string> paths, RenameRule rule) => _renamer.PreviewAsync(paths, rule);

    /// <summary>Cuáles de esos nombres, ya decididos, no se puede poner y por qué: no valen, o chocan con otro. No cambia nada.</summary>
    public Task<IReadOnlyList<RenameStep>> CheckRenameAsync(IReadOnlyList<RenameStep> steps) => _renamer.CheckAsync(steps);

    /// <summary>
    /// Cambia los nombres. Vale lo que dio <see cref="PreviewRenameAsync"/> o una lista a mano, también si unos se pasan el nombre a otros. Los que tienen
    /// un problema se dejan. En una carpeta en la que algo de lo pedido se está copiando no cambia ninguno, y lo dice.
    /// </summary>
    public Operation Rename(IReadOnlyList<RenameStep> steps) => Add(_renamer.Start(steps));

    /// <summary>En qué se distinguen dos carpetas: las de los dos paneles.</summary>
    /// <exception cref="ArgumentException">Una está dentro de la otra.</exception>
    /// <exception cref="DirectoryNotFoundException">Una no existe.</exception>
    public Task<Comparison> CompareAsync(string left, string right, CompareOptions? options = null, IProgress<OperationProgress>? progress = null, CancellationToken cancel = default) =>
        _comparer.CompareAsync(left, right, options ?? new CompareOptions(), progress, cancel);

    /// <summary>Lo que habría que hacer para igualarlas. En lo dudoso propone no tocar nada. Se puede cambiar antes de dárselo a <see cref="Sync"/>.</summary>
    /// <param name="deleteExtra">Al igualar a un lado, borrar de él lo que el otro no tiene. Por defecto no.</param>
    public static IReadOnlyList<SyncStep> PlanSync(Comparison comparison, SyncWay way, bool deleteExtra = false) => Syncer.Plan(comparison, way, deleteExtra);

    /// <summary>Hace esos pasos: borra lo que se dijo y copia lo demás con el motor.</summary>
    /// <param name="toTrash">Lo que se borra va a la papelera. Por defecto se borra del todo.</param>
    public Operation Sync(Comparison comparison, IReadOnlyList<SyncStep> steps, bool toTrash = false) => Add(_syncer.Start(comparison, steps, toTrash));

    /// <summary>Los ficheros repetidos en unas carpetas, de cualquier disco, se llamen como se llamen. Qué sobra lo decide la persona.</summary>
    public Task<Duplicates> FindDuplicatesAsync(IReadOnlyList<string> folders, DuplicateOptions? options = null, IProgress<OperationProgress>? progress = null, CancellationToken cancel = default) =>
        _duplicates.FindAsync(Requested.Outermost(folders), options ?? new DuplicateOptions(), progress, cancel);

    /// <summary>La suma de cada fichero, también los de dentro de las carpetas.</summary>
    public Task<IReadOnlyList<Checksum>> ChecksumAsync(IReadOnlyList<string> paths, ChecksumKind kind = ChecksumKind.Sha256, IProgress<OperationProgress>? progress = null, CancellationToken cancel = default) =>
        _checksums.SumAsync(Requested.Outermost(paths), kind, progress, cancel);

    /// <summary>Esas sumas como las guardan los demás programas, para un fichero que esté en esa carpeta.</summary>
    public static string ChecksumText(IReadOnlyList<Checksum> sums, string folder) => ChecksumRules.ToText(sums, FilePath.Full(folder));

    /// <summary>Comprueba los ficheros de una lista de sumas guardada (<c>.sha256</c>, <c>.md5</c>…): si siguen como cuando se hizo.</summary>
    /// <exception cref="ArgumentException">No es una lista de sumas.</exception>
    public Task<IReadOnlyList<CheckedFile>> CheckAsync(string list, IProgress<OperationProgress>? progress = null, CancellationToken cancel = default) => _checksums.CheckAsync(list, progress, cancel);
}
