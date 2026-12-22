using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Dispatch;

/// <summary>
/// Una lectura compartida (<c>ReadShared</c>) terminó de leer su fichero: lo leído puede seguir escribiéndose, pero su
/// lector puede empezar otro.
/// </summary>
/// <param name="Failed">No se pudo leer entero.</param>
internal sealed record SharedReadDone(long Read, bool Failed = false) : ICommand;

/// <summary>Un disco que ayuda a otro (<paramref name="Volume"/>) acabó una lectura.</summary>
internal sealed record HelpedReadDone(string Volume, string Disk, bool Worked) : IFact;
