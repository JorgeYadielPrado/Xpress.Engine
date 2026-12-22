using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Planning;

namespace Xpress.Engine.Copy.Next.Features.AlreadyThere;

/// <summary>Le toca entrar a un lote planificado: ver qué está repetido, con todo lo anterior ya contado.</summary>
/// <param name="Online">Los destinos conectados, con su raíz: en ellos se comprueba en el disco.</param>
internal sealed record SiftDue(FilesPlanned Plan, IReadOnlyDictionary<TargetId, string> Online) : IFact;

/// <summary>El lote, con lo repetido ya omitido y lo que sustituye a otro, marcado.</summary>
internal sealed record PlanSifted(long Scan, IReadOnlyList<PlannedFile> Files) : IFact;

/// <summary>Algo que la sesión dejó en un destino y de lo que depende una decisión: ¿sigue ahí?</summary>
/// <param name="Same">Tiene que ser este mismo fichero (tamaño y fecha); null, basta con que haya algo.</param>
internal sealed record ThereCheck(TargetId Target, string Relative, string Path, SourceFile? Same);

/// <summary>Mirarlo en el disco (E/S: su trabajador).</summary>
internal sealed record CheckThere(long Scan, IReadOnlyList<ThereCheck> Checks, TimeSpan Tolerance) : IEffect;

/// <summary>De lo mirado, lo que sigue ahí.</summary>
internal sealed record ThereChecked(long Scan, IReadOnlySet<(TargetId Target, string Relative)> There) : ICommand;

/// <summary>Lo mismo que <see cref="SiftDue"/>, sin efecto, para una vista previa: lo que habría que mirar en el disco.</summary>
internal sealed record PreviewChecks(IReadOnlyList<PlannedFile> Files, RepeatPolicy Policy, IReadOnlyDictionary<TargetId, string> Online) : IRequest<IReadOnlyList<ThereCheck>>;

/// <summary>Y con lo mirado, cómo quedaría.</summary>
internal sealed record PreviewSift(IReadOnlyList<PlannedFile> Files, RepeatPolicy Policy, IReadOnlySet<(TargetId Target, string Relative)> There) : IRequest<IReadOnlyList<PlannedFile>>;
