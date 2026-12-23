using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Memory;

/// <summary>
/// Cambia la memoria en marcha (ya resuelta para el equipo). Los topes por destino, el modo y la reserva
/// valen para lo que empiece después; el techo es el del motor creado. Contesta si el techo pedido es
/// otro y hace falta crear el motor de nuevo para tenerlo.
/// </summary>
internal sealed record ApplyMemory(MemoryProfile Profile) : IRequest<bool>;

/// <summary>La memoria vigente.</summary>
internal sealed record GetMemory : IRequest<MemoryProfile>;

/// <summary>La memoria cambió: quien la usa toma los valores nuevos para lo que empiece.</summary>
internal sealed record MemoryChanged(MemoryProfile Profile) : IFact;

/// <summary>Toca mirar la RAM libre del sistema (lo programa la propia feature cada segundo).</summary>
internal sealed record SampleFreeRam : ICommand;

/// <summary>Leer la RAM libre del sistema.</summary>
internal sealed record ReadFreeRam : IEffect;

/// <summary>La RAM libre leída (null si el sistema no la da).</summary>
internal sealed record FreeRamRead(long? Bytes) : ICommand;

/// <summary>La RAM libre del sistema ahora: el reparto la usa para decidir cuánto reserva una lectura.</summary>
internal sealed record FreeRamChanged(long? Bytes) : IFact;

/// <summary>Lleva un rato sin copiarse nada.</summary>
internal sealed record IdleDue : ICommand;

/// <summary>Devolver al sistema la RAM que ya no se usa.</summary>
internal sealed record ReturnRam : IEffect;

/// <summary>Toca mirar si sobra RAM mientras se copia.</summary>
internal sealed record TrimDue : ICommand;

/// <summary>Devolver la guardada que no se ha usado últimamente.</summary>
internal sealed record TrimRam : IEffect;
