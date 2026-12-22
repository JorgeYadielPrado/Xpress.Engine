using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Dispatch;

/// <summary>
/// Una lectura compartida (<c>ReadShared</c>) terminó de leer su fichero: lo leído puede seguir escribiéndose, pero su
/// lector puede empezar otro.
/// </summary>
internal sealed record SharedReadDone(long Read) : ICommand;
