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

/// <summary>Un disco que ayuda a otro (<paramref name="Volume"/>) acabó una lectura.</summary>
internal sealed record HelpedReadDone(string Volume, string Disk, bool Worked) : IFact;
