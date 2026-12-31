using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Targets;

/// <summary>
/// Da de alta un destino ya comprobado: la fachada mira antes que su raíz existe (el motor nunca la crea),
/// lee su marca y prueba en el disco qué candidatos por identidad tienen allí sus ficheros. Contesta con
/// su id: el de un destino que vuelve, si es seguro que es él (<see cref="TargetDoor"/>), o uno nuevo.
/// </summary>
/// <param name="Device">El aparato que hay en esa raíz.</param>
/// <param name="Marker">La sesión que dice la marca de su raíz (null: sin marca).</param>
/// <param name="MarkedAt">Cuándo se escribió esa marca.</param>
/// <param name="Moved">El destino de esa marca figura en otra raíz, y ya no está allí: es este.</param>
/// <param name="Damaged">Su marca está estropeada.</param>
/// <param name="Uuid">Qué aparato dice ser.</param>
/// <param name="Evidenced">Candidatos por identidad (<see cref="FindByIdentity"/>) con ficheros suyos en esta raíz.</param>
/// <param name="IsSame">El destino de esa marca está en otra raíz, y es este mismo disco visto por otro camino.</param>
/// <param name="Known">No lo dice, pero se sabe cuál es.</param>
internal sealed record RegisterTarget(
    IDevice Device,
    TargetConfig Config,
    Guid? Marker = null,
    DateTimeOffset? MarkedAt = null,
    bool Moved = false,
    bool Damaged = false,
    Guid? Uuid = null,
    IReadOnlyList<TargetId>? Evidenced = null,
    bool IsSame = false,
    Guid? Known = null) : IRequest<TargetId>;

/// <summary>Dónde está conectado el destino de esa marca o con ese uuid. Null: no lo hay, o no está conectado.</summary>
internal sealed record WhereIs(Guid? Session, Guid? Uuid = null) : IRequest<string?>;

/// <summary>Un destino desconectado que podría ser el dispositivo que llega, con lo que dejó en él (para probarlo).</summary>
internal sealed record IdentityCandidate(TargetId Target, IReadOnlyList<(string Relative, long Length)> Sample);

/// <summary>Los destinos desconectados que, sin marca, podrían ser este dispositivo por su identidad.</summary>
/// <param name="Damaged">Trae una marca estropeada: también puede ser uno que la tenía.</param>
internal sealed record FindByIdentity(DeviceIdentity Identity, bool Damaged = false) : IRequest<IReadOnlyList<IdentityCandidate>>;

/// <summary>Hay un destino nuevo con esa raíz, esa configuración y esa sesión.</summary>
/// <param name="Online">False: viene de una sesión guardada y su dispositivo no está; espera.</param>
/// <param name="HadMarker">Tuvo su marca (sesión guardada): solo se le reconoce por ella.</param>
/// <param name="Adopted">Su sesión es la de la marca que ya tenía (de otro arranque): la marca ya está.</param>
/// <param name="IsClean">No trae marca, o la que trae es copia de la de otro que está conectado: se le deja ya la suya.</param>
internal sealed record TargetRegistered(TargetId Id, string Root, TargetConfig Config, Guid Session = default, bool Adopted = false, bool Online = true, bool HadMarker = false, DeviceIdentity? Identity = null, bool IsClean = false) : IFact;

/// <summary>Un destino desconectado es el dispositivo que llega a esa raíz: lo reengancha quien lleva la conexión.</summary>
internal sealed record TargetReclaimed(TargetId Id, string Root, ReconnectHow How) : IFact;

/// <summary>
/// Otro dispositivo ocupa la raíz de un destino conectado (no tiene su marca, o no es su identidad): el de
/// antes se da por desconectado y espera al suyo.
/// </summary>
internal sealed record TargetDisplaced(TargetId Id) : IFact;

/// <summary>Un destino sin nada (vacío, sin trabajo nunca) se retira: sobraba al reconectar otro en su raíz.</summary>
internal sealed record TargetRetired(TargetId Id) : IFact;

/// <summary>El dispositivo traía la marca válida de una sesión de otro arranque: sigue con ella.</summary>
internal sealed record SessionAdopted(TargetId Id, Guid Session, DateTimeOffset? MarkedAt) : IFact;

/// <summary>Un dispositivo podría ser el de varias sesiones desconectadas: entró como nuevo y no se adivina.</summary>
internal sealed record Ambiguous(TargetId NewTarget, IReadOnlyList<TargetId> Candidates) : IFact;

/// <summary>Un destino nuevo tiene los mismos datos que otro conectado (o su marca, clonada).</summary>
internal sealed record Duplicated(TargetId NewTarget, TargetId Existing) : IFact;

/// <summary>
/// Reengancha a mano un destino desconectado en otra raíz. Un destino vacío registrado en esa raíz sobra y
/// se retira. Contesta null si se hizo, o por qué no.
/// </summary>
/// <param name="IsSame">Es el mismo disco por otro camino (le dieron letra): vale también conectado.</param>
/// <param name="Uuid">Qué aparato dice ser el de esa raíz.</param>
internal sealed record ReconnectTarget(TargetId Target, string Root, bool IsSame = false, Guid? Uuid = null) : IRequest<TextKey?>;

/// <summary>
/// El aparato de un destino conectado es ese. Si otro lo esperaba desconectado, vuelve a él y este sobra; con algo copiado ya, sigue donde
/// está y solo se le pone. Contesta null si se hizo, o por qué no.
/// </summary>
internal sealed record IdentifyTarget(TargetId Target, Guid Uuid) : IRequest<TextKey?>;

/// <summary>Se vio que un destino conectado es quien dice, y estos son sus números de serie: el del volumen cambia al formatearlo.</summary>
internal sealed record SetIdentity(TargetId Target, DeviceIdentity Identity) : ICommand;

/// <summary>Empieza una sesión nueva en un destino sin trabajo abierto: lo entregado se olvida. Contesta la sesión, o por qué no.</summary>
internal sealed record ResetSession(TargetId Target) : IRequest<(Guid? Session, TextKey? Error)>;

/// <summary>Un destino empezó una sesión nueva: lo entregado se olvida y su marca se reescribe.</summary>
internal sealed record SessionRenewed(TargetId Target, Guid Session) : IFact;

/// <summary>La sesión de un destino (la de su marca).</summary>
internal sealed record GetSession(TargetId Target) : IRequest<Guid?>;

/// <summary>Los destinos registrados (sin los retirados), en orden de alta.</summary>
internal sealed record ListTargets : IRequest<IReadOnlyList<TargetId>>;

/// <summary>Le pone (o quita, vacío) un alias a un destino. Siempre en mayúsculas.</summary>
internal sealed record SetAlias(TargetId Target, string? Alias) : ICommand;

/// <summary>El alias de un destino cambió.</summary>
internal sealed record AliasChanged(TargetId Target) : IFact;

/// <summary>El alias de un destino (null: sin alias).</summary>
internal sealed record GetAlias(TargetId Target) : IRequest<string?>;

/// <summary>Lo que el cliente quiere anotar de un destino (nombre, tipo…). El motor no lo mira: va al historial.</summary>
internal sealed record SetLabels(TargetId Target, IReadOnlyDictionary<string, string> Labels) : ICommand;

/// <summary>Las etiquetas de un destino cambiaron.</summary>
internal sealed record TargetLabeled(TargetId Target, IReadOnlyDictionary<string, string> Labels) : IFact;

/// <summary>La configuración de ahora de un destino.</summary>
internal sealed record GetConfig(TargetId Target) : IRequest<TargetConfig?>;

/// <summary>Cambia cómo se escribe en un destino lo próximo que se empiece. Contesta null, o por qué no.</summary>
internal sealed record SetWriteMode(TargetId Target, WriteMode Mode) : IRequest<TextKey?>;

/// <summary>Cambia la prioridad de un destino: con más, su lector lo atiende antes. Por defecto 0.</summary>
internal sealed record SetPriority(TargetId Target, int Priority) : ICommand;

/// <summary>La prioridad de un destino cambió.</summary>
internal sealed record TargetPriorityChanged(TargetId Target, int Priority) : IFact;

/// <summary>Los conectados que son una carpeta de este equipo, con su raíz.</summary>
internal sealed record GetFolders : IRequest<IReadOnlyList<(TargetId Target, string Root)>>;

/// <summary>Cómo se llama cada destino: su alias o, sin él, su raíz.</summary>
internal sealed record GetNames : IRequest<IReadOnlyDictionary<TargetId, string>>;
