using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Targets;

/// <summary>
/// Da de alta un destino ya comprobado (la fachada mira que su raíz existe antes: el motor nunca la
/// crea). Contesta con su id; la misma raíz registrada dos veces es el mismo destino.
/// </summary>
internal sealed record RegisterTarget(string Root, TargetConfig Config) : IRequest<TargetId>;

/// <summary>Hay un destino nuevo con esa raíz y esa configuración.</summary>
internal sealed record TargetRegistered(TargetId Id, string Root, TargetConfig Config) : IFact;

/// <summary>Cambia la prioridad de un destino: con más, su lector lo atiende antes. Por defecto 0.</summary>
internal sealed record SetPriority(TargetId Target, int Priority) : ICommand;

/// <summary>La prioridad de un destino cambió.</summary>
internal sealed record TargetPriorityChanged(TargetId Target, int Priority) : IFact;
