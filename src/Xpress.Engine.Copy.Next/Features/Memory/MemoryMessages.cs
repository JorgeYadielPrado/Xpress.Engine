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
