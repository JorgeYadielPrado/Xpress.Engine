using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Dispatch;

/// <summary>
/// Una lectura compartida (<c>ReadShared</c>) terminó de leer su fichero: lo leído puede seguir escribiéndose, pero su
/// lector puede empezar otro.
/// </summary>
/// <param name="Failed">No se pudo leer entero.</param>
internal sealed record SharedReadDone(long Read, bool Failed = false) : ICommand;

/// <summary>Un destino escribió un trozo de lo que tenía leído: esa RAM ya está libre.</summary>
internal sealed record LaneWrote(TransferId Id, int Bytes) : ICommand;

/// <summary>Empieza una lectura compartida.</summary>
/// <param name="Volume">El lector: el disco del original.</param>
/// <param name="Disk">El que lee: el mismo, o uno que ayuda.</param>
internal sealed record ReadBegan(long Read, string Volume, string Disk, string Path, long Length, IReadOnlyList<TargetId> Targets, long From) : IFact;

/// <summary>Esa lectura acabó.</summary>
internal sealed record ReadEnded(long Read, bool Worked) : IFact;

/// <summary>Un lector espera a un destino que está parado.</summary>
internal sealed record InTheWay(TargetId Target) : ICommand;

/// <summary>La pausa interna de esos destinos ya no es un momento: los demás no los esperan más.</summary>
internal sealed record BriefDue(IReadOnlyList<TargetId> Targets) : ICommand;

/// <summary>Pasó el margen: si sigue parado, deja paso a los demás.</summary>
/// <param name="ForRam">Lo que falta es la RAM que ocupa.</param>
internal sealed record MakeWayDue(TargetId Target, bool ForRam) : ICommand;

/// <summary>Un disco que ayuda a otro (<paramref name="Volume"/>) acabó una lectura.</summary>
internal sealed record HelpedReadDone(string Volume, string Disk, bool Worked) : IFact;
