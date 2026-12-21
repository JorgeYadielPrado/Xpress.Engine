using System.Collections.Concurrent;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// Los búferes de los trozos compartidos, reutilizados mientras se copia. <c>ArrayPool.Shared</c> guarda
/// pocos de varios MB: con trozos de 7 MB creaba uno nuevo (a cero) casi en cada lectura y el recolector
/// frenaba la copia a varios discos. Cuando no hay ninguna lectura en curso ni búfer en uso, suelta los
/// guardados: sin trabajo, la RAM vuelve a 0. Pieza hoja segura entre hilos: no toca el estado del motor.
/// </summary>
internal sealed class BlockPool(int chunk)
{
    /// <summary>Cuántos búferes libres se guardan como mucho mientras se copia.</summary>
    internal const int MaxIdle = 64;

    private readonly ConcurrentBag<byte[]> _idle = [];
    private int _idleCount;
    private int _inUse;
    private int _reads;

    public int Chunk => chunk;

    /// <summary>Búferes guardados ahora mismo (diagnóstico y tests).</summary>
    public int Idle => Volatile.Read(ref _idleCount);

    /// <summary>Búferes alquilados y aún no devueltos.</summary>
    public int InUse => Volatile.Read(ref _inUse);

    public byte[] Rent()
    {
        Interlocked.Increment(ref _inUse);
        if (_idle.TryTake(out var buffer))
        {
            Interlocked.Decrement(ref _idleCount);
            return buffer;
        }
        return GC.AllocateUninitializedArray<byte>(chunk);
    }

    public void Return(byte[] buffer)
    {
        if (Interlocked.Increment(ref _idleCount) <= MaxIdle) _idle.Add(buffer);
        else Interlocked.Decrement(ref _idleCount);
        // El último en volver sin lecturas en curso: no hay trabajo, se suelta lo guardado. Si justo
        // empieza otra lectura, como mucho crea un búfer nuevo.
        if (Interlocked.Decrement(ref _inUse) == 0 && Volatile.Read(ref _reads) == 0) Clear();
    }

    /// <summary>Empieza una lectura compartida: mientras dure, lo guardado no se suelta.</summary>
    public void ReadStarted() => Interlocked.Increment(ref _reads);

    /// <summary>Acabó una lectura. Si era la última y nada está en uso, se suelta lo guardado.</summary>
    public void ReadEnded()
    {
        if (Interlocked.Decrement(ref _reads) == 0 && Volatile.Read(ref _inUse) == 0) Clear();
    }

    /// <summary>Suelta todo lo guardado.</summary>
    public void Clear()
    {
        while (_idle.TryTake(out _)) Interlocked.Decrement(ref _idleCount);
    }
}
