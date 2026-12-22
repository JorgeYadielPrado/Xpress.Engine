using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Jobs;

namespace Xpress.Engine.Copy.Next.Features.Planning;

/// <summary>Un fichero de origen tal como estaba al mirarlo, y la raíz de su volumen (decide su lector).</summary>
/// <param name="Drop">La carpeta tirada de la que viene (null: se tiró el fichero suelto).</param>
internal sealed record SourceFile(string FullPath, long Length, DateTime LastWriteUtc, string Volume, string? Drop = null);

/// <summary>Un fichero que ya hay en el destino: su tamaño y su fecha.</summary>
internal readonly record struct Stamp(long Length, DateTime LastWriteUtc);

/// <summary>Dónde iría un fichero en un destino y qué hay ya allí.</summary>
internal sealed record Placement(TargetId Target, string Relative, string Destination, Stamp? Existing);

/// <summary>Un fichero del origen y dónde va en cada destino.</summary>
internal sealed record ScannedFile(SourceFile Source, IReadOnlyList<Placement> Placements);

/// <summary>Algo tirado que no se pudo recorrer.</summary>
internal sealed record ScanFailure(string Path, ReasonCode Code, string? Detail);

/// <summary>Una carpeta tirada y su volumen.</summary>
internal sealed record ScannedFolder(string Path, string Volume);

/// <summary>Un destino de la tirada, con lo que el expansor necesita saber de él.</summary>
/// <param name="Online">Sin él, no se mira lo que hay en su raíz: podría ser de otro dispositivo.</param>
internal sealed record ScanTarget(TargetId Id, string Root, Structure Structure, bool Online = true);

/// <summary>Recorrer lo tirado y mirar los destinos (E/S: lo hace el trabajador de planificación).</summary>
/// <param name="Strict">Lo que no se pueda ver cuenta como fallo, y sin lotes: si se va a borrar lo que sobra, hay que verlo todo.</param>
/// <param name="Fixed">En vez de recorrer rutas, estos ficheros, cada uno a su sitio ya decidido.</param>
/// <param name="Scan">Cuál de los recorridos de la tirada (una tirada puede tener varios: lo añadido).</param>
internal sealed record ScanSources(JobId Job, long Scan, IReadOnlyList<string> Paths, IReadOnlyList<ScanTarget> Targets, bool OnlyFiles, bool LookAtTargets, IReadOnlyList<FixedFile>? Fixed = null, bool Strict = false) : IEffect;

/// <summary>
/// Lo recorrido, en orden natural: un lote o, con <paramref name="Last"/>, lo que quedaba y lo que falló.
/// Los lotes de un recorrido llegan en orden, y los recorridos, en el orden en que se tiraron.
/// </summary>
internal sealed record SourcesScanned(JobId Job, long Scan, IReadOnlyList<ScannedFile> Files, IReadOnlyList<ScanFailure> Failures, bool Last = true, IReadOnlyList<ScannedFolder>? Folders = null) : ICommand;

/// <summary>Lo decidido para un fichero en un destino: copiarlo (Skip null) u omitirlo con su razón.</summary>
internal sealed record PlannedFile(TargetId Target, SourceFile Source, string Relative, string Destination, ReasonCode? Skip);

/// <summary>Dejar los destinos como el origen: qué se hace y dónde se puede borrar.</summary>
/// <param name="Incomplete">El origen no se vio entero.</param>
/// <param name="Scopes">Por destino, las carpetas (relativas) que ocupan las tiradas; null si alguna sería la raíz.</param>
/// <param name="Folders">Las carpetas tiradas.</param>
internal sealed record SyncOrder(CopyMode Mode, TimeSpan Tolerance, bool Incomplete, IReadOnlyDictionary<TargetId, IReadOnlyList<string>?> Scopes, IReadOnlyList<string> Folders);

/// <summary>
/// Lo que hay que hacer con lo tirado, destino a destino y en su orden. Falta ver si cabe: lo que se
/// encola sale de <c>FilesAdmitted</c>.
/// </summary>
/// <param name="Last">Con esto termina el recorrido (con lotes, el último).</param>
internal sealed record FilesPlanned(JobId Job, IReadOnlyList<PlannedFile> Files, long Scan = 0, bool Last = true, SyncOrder? Sync = null) : IFact;

/// <summary>Se planificó un recorrido de la tirada (lo que falló al recorrer va aparte).</summary>
internal sealed record PlanFinished(JobId JobId, IReadOnlyList<ScanFailure> Failures) : IFact;
