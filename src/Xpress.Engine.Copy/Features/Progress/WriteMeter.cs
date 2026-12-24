using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Xpress.Engine.Copy.Features.Pipeline;

namespace Xpress.Engine.Copy.Features.Progress;

/// <summary>Lo escrito hasta ahora.</summary>
internal interface IWriteCounts
{
    /// <summary>En un destino, en todo el motor.</summary>
    public long Of(TargetId target);

    /// <summary>De un fichero en curso.</summary>
    public long Of(TransferId transfer);

    /// <summary>Desde cuándo se espera a que un destino conteste. Null si no se le está pidiendo nada.</summary>
    public DateTimeOffset? AskedAt(TargetId target);

    /// <summary>Un fichero ya no está en curso.</summary>
    public void Forget(TransferId transfer);
}

/// <summary>
/// Cuenta lo que se escribe, trozo a trozo, sin pasar por el coordinador: con muchos discos rápidos serían miles de
/// mensajes por segundo para una cifra que se mira dos veces. Pieza hoja segura entre hilos.
/// </summary>
internal sealed class WriteMeter(TimeProvider time) : IWriteMeter, IWriteCounts
{
    private readonly ConcurrentDictionary<TargetId, StrongBox<long>> _targets = new();
    private readonly ConcurrentDictionary<TransferId, long> _files = new();

    public void Wrote(TargetId target, TransferId transfer, int bytes, long upTo)
    {
        Interlocked.Add(ref _targets.GetOrAdd(target, _ => new StrongBox<long>()).Value, bytes);
        _files[transfer] = upTo;
    }

    private readonly ConcurrentDictionary<TargetId, Ask> _asks = new();

    private sealed class Ask(DateTimeOffset at, Action<Ask> done) : IDisposable
    {
        public DateTimeOffset At { get; } = at;

        public void Dispose() => done(this);
    }

    public IDisposable Asks(TargetId target) =>
        _asks[target] = new Ask(time.GetUtcNow(), ask => _asks.TryRemove(KeyValuePair.Create(target, ask)));

    public DateTimeOffset? AskedAt(TargetId target) => _asks.TryGetValue(target, out var ask) ? ask.At : null;

    public long Of(TargetId target) => _targets.TryGetValue(target, out var written) ? Interlocked.Read(ref written.Value) : 0;

    public long Of(TransferId transfer) => _files.GetValueOrDefault(transfer);

    public void Forget(TransferId transfer) => _files.TryRemove(transfer, out _);
}
