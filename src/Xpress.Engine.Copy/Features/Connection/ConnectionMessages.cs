using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Connection;

/// <summary>Un destino se desconectó: lo que escribe se corta y vuelve a la cola sin gastar nada.</summary>
internal sealed record TargetWentOffline(TargetId Target, string Root) : IFact;

/// <summary>Un destino desconectado volvió (quizá en otra raíz) y sigue con su sesión.</summary>
internal sealed record TargetCameBack(TargetId Target, string OldRoot, string NewRoot, ReconnectHow How) : IFact;

/// <summary>
/// Si un destino puede escribir: conectado, y con su marca ya puesta (o sin marca configurada). Quien
/// lleva las puertas de cada destino (la pausa) lo junta con lo suyo.
/// </summary>
internal sealed record TargetReadiness(TargetId Target, bool Online, bool Marked) : IFact;

/// <summary>Un intento falló en este destino: ¿sigue ahí? (una vigilancia por destino, no por fichero).</summary>
internal sealed record DeviceInDoubt(TargetId Target) : IFact;

/// <summary>Lo que se supo del destino en duda: si sigue respondiendo.</summary>
internal sealed record DeviceCheckDone(TargetId Target, bool Responds) : IFact;

/// <summary>Le toca mirar los destinos (lo entrega el temporizador central).</summary>
internal sealed record WatchDue : ICommand;

/// <summary>Lo que se mira de un destino en cada vuelta.</summary>
/// <param name="Sample">Ficheros que la sesión dejó en él (ruta relativa y tamaño): prueba de que es él si no tiene marca.</param>
internal sealed record TargetLook(TargetId Target, string Root, bool Connected, bool ReadMarker, IReadOnlyList<(string Relative, long Length)> Sample);

/// <summary>Mirar unos destinos, cada uno con plazo (E/S: lo hace su trabajador).</summary>
internal sealed record WatchTargets(IReadOnlyList<TargetLook> Looks) : IEffect;

/// <summary>Cómo contestó la raíz de un destino.</summary>
internal enum RootAnswer
{
    /// <summary>Está.</summary>
    There,

    /// <summary>No está.</summary>
    Gone,

    /// <summary>No contestó a tiempo: no se sabe (un disco saturado no es uno desconectado).</summary>
    Unknown,
}

/// <summary>Lo visto de un destino.</summary>
/// <param name="MarkerRead">Se pudo leer la marca (no es lo mismo que no tenerla).</param>
/// <param name="Evidence">Alguno de los ficheros de la muestra está, con su tamaño.</param>
internal sealed record TargetSeen(TargetId Target, RootAnswer Root, bool MarkerRead, Guid? Marker, bool Evidence, bool Damaged = false);

/// <summary>Lo que contestaron los destinos mirados.</summary>
internal sealed record TargetsWatched(IReadOnlyList<TargetSeen> Seen) : ICommand;

/// <summary>Vigilar un destino tras un error: si deja de responder dentro del plazo, se desconectó.</summary>
internal sealed record CheckDevice(TargetId Target, string Root) : IEffect;

/// <summary>Lo que dio la vigilancia de un destino.</summary>
internal sealed record DeviceChecked(TargetId Target, bool Responds) : ICommand;

/// <summary>Dejar la marca de sesión en la raíz de un destino.</summary>
/// <param name="Alias">El nombre que se le puso.</param>
/// <param name="Note">La nota del cliente. Null: la que tenga.</param>
internal sealed record WriteMarker(TargetId Target, string Root, Guid Session, string? Alias, string? Note) : IEffect;

/// <summary>Se intentó dejar la marca: si quedó.</summary>
internal sealed record MarkerWritten(WriteMarker Asked, bool Written) : ICommand;

/// <summary>Cambiar la nota que un destino lleva en su marca.</summary>
internal sealed record SetNote(TargetId Target, string Note) : ICommand;

/// <summary>El propio destino dijo que ya no atiende, aunque el sistema aún lo vea.</summary>
internal sealed record DeviceGone(TargetId Target) : IFact;

/// <summary>Un parcial de este destino no se pudo quitar (el dispositivo se fue con él): se quita cuando vuelva.</summary>
internal sealed record PartLeft(TargetId Target, string Part) : ICommand;

/// <summary>Quitar parciales que quedaron en un destino que volvió (rutas relativas a su raíz).</summary>
internal sealed record CleanParts(string Root, IReadOnlyList<string> Parts) : IEffect;

/// <summary>La marca de sesión de un destino quedó en su dispositivo.</summary>
internal sealed record MarkerPlaced(TargetId Target) : IFact;

/// <summary>Dónde está un destino ahora; null si no está (desconectado o retirado).</summary>
internal sealed record GetPlace(TargetId Target) : IRequest<string?>;

/// <summary>Si un destino está conectado.</summary>
internal sealed record GetConnected(TargetId Target) : IRequest<bool>;
