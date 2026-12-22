using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Xpress.Engine.Copy.Next.Features.Pipeline;

namespace Xpress.Engine.Copy.Next.Features.Progress;

/// <summary>Lo escrito hasta ahora.</summary>
internal interface IWriteCounts
{
    /// <summary>En un destino, en todo el motor.</summary>
    long Of(TargetId target);

    /// <summary>De un fichero en curso.</summary>
    long Of(TransferId transfer);

    /// <summary>Un fichero ya no está en curso.</summary>
    void Forget(TransferId transfer);
}

/// <summary>
/// Cuenta lo que se escribe, trozo a trozo, sin pasar por el coordinador: con muchos discos rápidos serían miles de
/// mensajes por segundo para una cifra que se mira dos veces. Pieza hoja segura entre hilos.
/// </summary>
internal sealed class WriteMeter : IWriteMeter, IWriteCounts
{
    private readonly ConcurrentDictionary<TargetId, StrongBox<long>> _targets = new();
    private readonly ConcurrentDictionary<TransferId, long> _files = new();

    public void Wrote(TargetId target, TransferId transfer, int bytes, long upTo)
    {
        Interlocked.Add(ref _targets.GetOrAdd(target, _ => new StrongBox<long>()).Value, bytes);
        _files[transfer] = upTo;
    }

    public long Of(TargetId target) => _targets.TryGetValue(target, out var written) ? Interlocked.Read(ref written.Value) : 0;

    public long Of(TransferId transfer) => _files.GetValueOrDefault(transfer);

    public void Forget(TransferId transfer) => _files.TryRemove(transfer, out _);
}
