using System.Collections.Concurrent;
using Xpress.Engine.Copy.Next.Features.Pipeline;

namespace Xpress.Engine.Copy.Next.Features.Progress;

/// <summary>
/// Cuenta lo que lee cada lectura en curso y si está esperando, trozo a trozo y sin pasar por el coordinador. Pieza hoja segura entre hilos.
/// </summary>
internal sealed class ReadMeter
{
    private readonly ConcurrentDictionary<long, OneRead> _reads = new();

    /// <summary>Quien lee apunta aquí lo suyo.</summary>
    public IReadWatch Of(long read) => _reads.GetOrAdd(read, _ => new OneRead());

    public (long Bytes, bool Waits) Now(long read) => _reads.TryGetValue(read, out var watch) ? watch.Now : default;

    /// <summary>La lectura acabó: contesta lo que leyó y se olvida.</summary>
    public long Take(long read) => _reads.TryRemove(read, out var watch) ? watch.Now.Bytes : 0;

    private sealed class OneRead : IReadWatch
    {
        private long _bytes;
        private volatile bool _waits;

        public (long Bytes, bool Waits) Now => (Interlocked.Read(ref _bytes), _waits);

        public void Got(int bytes) => Interlocked.Add(ref _bytes, bytes);

        void IReadWatch.Waits(bool waiting) => _waits = waiting;
    }
}
