using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Planning;

namespace Xpress.Engine.Copy.Next.Features.Sync;

/// <summary>Un destino en el momento de tocarlo.</summary>
/// <param name="Open">Rutas (relativas) hacia las que va algo en cola o copiándose: no se tocan.</param>
internal sealed record SyncView(TargetId Target, string Root, bool Online, IReadOnlySet<string> Open);

/// <summary>Cómo están unos destinos ahora (para la vista previa).</summary>
internal sealed record GetSyncViews(IReadOnlyList<TargetId> Targets) : IRequest<IReadOnlyList<SyncView>>;

/// <summary>Le toca a una tirada que deja los destinos como el origen: todo lo de antes ya está en cola o terminó.</summary>
internal sealed record SyncDue(FilesPlanned Plan, IReadOnlyList<SyncView> Targets) : IFact;

/// <summary>Un fichero que tiene que quedar en el destino.</summary>
/// <param name="CanMove">Se puede traer de otro sitio del destino (no es un vacío que se omite).</param>
internal readonly record struct ExpectedFile(string Relative, long Length, DateTime LastWriteUtc, bool CanMove);

/// <summary>Lo que hay en un destino dentro del alcance.</summary>
internal readonly record struct PresentFile(string Relative, long Length, DateTime LastWriteUtc);

/// <summary>Lo que hay que dejar en un destino, y dónde se puede borrar.</summary>
/// <param name="Protected">Las carpetas tiradas: si el alcance cae dentro de una, no se borra nada de ella.</param>
internal sealed record SyncRequest(
    TargetId Target,
    string Root,
    CopyMode Mode,
    TimeSpan Tolerance,
    IReadOnlyList<string> Scopes,
    IReadOnlyList<ExpectedFile> Expected,
    IReadOnlySet<string> Open,
    IReadOnlyList<string> Protected);

/// <summary>Borrar y mover en unos destinos (E/S: su trabajador).</summary>
internal sealed record SyncTargets(long Scan, IReadOnlyList<SyncRequest> Targets) : IEffect;

/// <summary>Dejarlo en cuanto se pueda: se canceló la tirada.</summary>
internal sealed record StopSync(long Scan) : IEffect;

/// <summary>Lo hecho en un destino.</summary>
/// <param name="Refused">Por qué no se tocó (o se dejó a medias).</param>
internal sealed record SyncOutcome(
    TargetId Target,
    IReadOnlyList<SyncFile> Deleted,
    IReadOnlyList<SyncMove> Moved,
    IReadOnlyList<ScanFailure> Failed,
    ReasonCode? Refused = null,
    string? Detail = null);

/// <summary>Lo hecho en todos los destinos de una tirada.</summary>
internal sealed record TargetsSynced(long Scan, IReadOnlyList<SyncOutcome> Outcomes) : ICommand;

/// <summary>En un destino se borró, se movió, o no se quiso tocar.</summary>
internal sealed record TargetSynced(JobId Job, string Root, SyncOutcome Outcome) : IFact;

/// <summary>Ya se puede encolar lo que falta por copiar.</summary>
internal sealed record PlanSynced(long Scan, IReadOnlyList<PlannedFile> Files) : IFact;
