using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Targets;

/// <summary>
/// Da de alta un destino ya comprobado (la fachada mira que su raíz existe antes: el motor nunca la
/// crea, y lee su marca de sesión). Contesta con su id. La misma raíz es el mismo destino mientras esté
/// conectado, o si vuelve con su marca; si no, es otro dispositivo en la misma ruta y es otro destino.
/// </summary>
/// <param name="Marker">La sesión que dice la marca de su raíz (null: sin marca).</param>
internal sealed record RegisterTarget(string Root, TargetConfig Config, Guid? Marker = null) : IRequest<TargetId>;

/// <summary>Hay un destino nuevo con esa raíz, esa configuración y esa sesión.</summary>
internal sealed record TargetRegistered(TargetId Id, string Root, TargetConfig Config, Guid Session = default) : IFact;

/// <summary>
/// Se registró la raíz de un destino desconectado y tiene su marca: es él, que volvió. Lo reengancha
/// quien lleva la conexión.
/// </summary>
internal sealed record TargetReclaimed(TargetId Id, string Root) : IFact;

/// <summary>
/// Se registró la raíz de un destino conectado que ya dejó su marca, y la que hay no es la suya: otro
/// dispositivo ocupa su ruta. El de antes se da por desconectado (espera al suyo).
/// </summary>
internal sealed record TargetDisplaced(TargetId Id) : IFact;

/// <summary>La sesión de un destino (la de su marca).</summary>
internal sealed record GetSession(TargetId Target) : IRequest<Guid?>;

/// <summary>Cambia la prioridad de un destino: con más, su lector lo atiende antes. Por defecto 0.</summary>
internal sealed record SetPriority(TargetId Target, int Priority) : ICommand;

/// <summary>La prioridad de un destino cambió.</summary>
internal sealed record TargetPriorityChanged(TargetId Target, int Priority) : IFact;
