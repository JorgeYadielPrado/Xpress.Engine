using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Planning;

namespace Xpress.Engine.Copy.Features.NoRoom;

/// <summary>Va a entrar un lote hacia estos destinos: medir su espacio. Contesta <see cref="RoomKnown"/>.</summary>
internal sealed record RoomWanted(long Ticket, IReadOnlyList<TargetId> Targets) : IFact;

/// <summary>Ya se sabe el espacio de los destinos de ese lote (o que no se puede saber).</summary>
internal sealed record RoomKnown(long Ticket) : IFact;

/// <summary>Le toca entrar: cortar lo que no cabe. Contesta <see cref="PlanCut"/> en el mismo turno.</summary>
internal sealed record CutDue(FilesPlanned Plan) : IFact;

/// <summary>El lote, con lo que no cabe ya marcado (<see cref="ReasonCode.NoRoom"/>).</summary>
internal sealed record PlanCut(FilesPlanned Plan) : IFact;

/// <summary>De una tirada, estos ficheros no caben en un destino.</summary>
internal sealed record NoRoomCut(JobId Job, TargetId Target, int Files, long Bytes) : IFact;

/// <summary>De una tirada, estos ficheros no caben en un destino y se descartan: no esperan.</summary>
internal sealed record NoRoomLeftOut(JobId Job, TargetId Target, int Files, long Bytes) : IFact;

/// <summary>Lo de «No caben» de un destino vuelve a planificarse en esa tirada.</summary>
internal sealed record Requeued(JobId Job, TargetId Target, int Files, long Bytes, bool Auto) : IFact;

/// <summary>Estas filas dejan de esperar sitio (se vació la lista, se canceló su destino, o su origen ya no está).</summary>
internal sealed record NoRoomDropped(TargetId Target, IReadOnlyList<TransferId> Ids) : IFact;

/// <summary>Un destino al que preguntarle el espacio libre.</summary>
/// <param name="Epoch">Por dónde iba su escritura al preguntar: si cambió al contestar, lo medido ya no vale.</param>
internal readonly record struct FreeLook(TargetId Target, string Root, long Epoch);

/// <summary>Medir el espacio libre de unos destinos (E/S, con plazo: lo hace su trabajador).</summary>
/// <param name="Ticket">El lote planificado que lo espera, o null si es una vuelta periódica.</param>
internal sealed record MeasureFree(long? Ticket, IReadOnlyList<FreeLook> Looks) : IEffect;

/// <summary>El espacio libre medido (null: no se sabe).</summary>
internal sealed record FreeMeasured(long? Ticket, IReadOnlyList<(FreeLook Look, long? Bytes)> Free) : ICommand;

/// <summary>Le toca mirar si ya hay sitio (lo entrega el temporizador central).</summary>
internal sealed record MeasureDue : ICommand;

/// <summary>Lo que no cupo en un destino, en orden.</summary>
internal sealed record GetNoRoom(TargetId Target) : IRequest<IReadOnlyList<NoRoomItem>>;

/// <summary>Vuelve a planificar lo que no cupo, en la tirada <paramref name="Job"/>. Contesta false si no había nada.</summary>
internal sealed record RequeueNoRoom(TargetId Target, JobId Job, IReadOnlyCollection<TransferId>? Only = null) : IRequest<bool>;

/// <summary>Qué se hace desde ahora con lo que no quepa en un destino (<see cref="CopyTarget.SetNoRoom"/>).</summary>
internal sealed record SetNoRoom(TargetId Target, bool Keep, bool AutoRequeue) : ICommand;

/// <summary>Vacía la lista de un destino. Contesta cuántos había.</summary>
internal sealed record ClearNoRoom(TargetId Target) : IRequest<int>;
