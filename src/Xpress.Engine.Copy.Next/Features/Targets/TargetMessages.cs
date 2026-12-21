using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Targets;

/// <summary>
/// Da de alta un destino ya comprobado (la fachada mira que su raíz existe antes: el motor nunca la
/// crea). Contesta con su id; la misma raíz registrada dos veces es el mismo destino.
/// </summary>
internal sealed record RegisterTarget(string Root, TargetConfig Config) : IRequest<TargetId>;

/// <summary>Hay un destino nuevo con esa raíz y esa configuración.</summary>
internal sealed record TargetRegistered(TargetId Id, string Root, TargetConfig Config) : IFact;
