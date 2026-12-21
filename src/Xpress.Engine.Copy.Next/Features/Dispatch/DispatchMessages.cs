using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Dispatch;

/// <summary>
/// El lector de un volumen terminó de leer su fichero (lo leído puede seguir escribiéndose): puede
/// empezar otro.
/// </summary>
internal sealed record SharedReadDone(string Volume) : ICommand;
