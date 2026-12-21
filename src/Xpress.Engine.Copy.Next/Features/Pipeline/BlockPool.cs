using System.Collections.Concurrent;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// Los búferes de los trozos compartidos y su techo de RAM (<see cref="MemoryProfile.SharedRam"/>): nunca
/// hay más trozos en uso de los que caben en él; quien pide uno con el techo lleno espera a que vuelva
/// otro (espera legítima, sin plazo). Se reutilizan mientras se copia: <c>ArrayPool.Shared</c> guarda
/// pocos de varios MB, creaba uno nuevo casi en cada lectura y el recolector frenaba la copia a varios
/// discos. Sin lecturas ni búferes en uso, suelta los guardados: sin trabajo, la RAM vuelve a 0.
/// Pieza hoja segura entre hilos: no toca el estado del motor.
/// </summary>
internal sealed class BlockPool
{
    /// <summary>Cuántos búferes libres se guardan como mucho mientras se copia.</summary>
    internal const int MaxIdle = 64;

    private readonly ConcurrentBag<BlockBuffer> _idle = [];
    private readonly SemaphoreSlim _room;
    private readonly BlockMemory _kind;
    private int _idleCount;
    private int _inUse;
    private int _reads;
    private long _liveBytes;

    public BlockPool(int chunk, long sharedRam, BlockMemory kind = BlockMemory.Managed)
    {
        Chunk = chunk;
        _kind = kind;
        Capacity = (int)Math.Clamp(sharedRam / chunk, 1, int.MaxValue);
        _room = new SemaphoreSlim(Capacity, Capacity);
    }

    public int Chunk { get; }

    /// <summary>Los búferes son memoria nativa.</summary>
    public bool Native => _kind == BlockMemory.Native;

    /// <summary>Cuántos trozos caben en el techo de RAM (al menos uno).</summary>
    public int Capacity { get; }

    /// <summary>Búferes guardados ahora mismo (diagnóstico y tests).</summary>
    public int Idle => Volatile.Read(ref _idleCount);

    /// <summary>Búferes alquilados y aún no devueltos.</summary>
    public int InUse => Volatile.Read(ref _inUse);

    /// <summary>Bytes de búferes vivos, en uso o guardados (con memoria nativa, lo que el sistema tiene dado).</summary>
    public long LiveBytes => Interlocked.Read(ref _liveBytes);

    /// <summary>Un búfer de un trozo; con el techo lleno, espera a que vuelva otro.</summary>
    public async ValueTask<BlockBuffer> RentAsync(CancellationToken cancellationToken)
    {
        await _room.WaitAsync(cancellationToken).ConfigureAwait(false);
        Interlocked.Increment(ref _inUse);
        if (_idle.TryTake(out var buffer))
        {
            Interlocked.Decrement(ref _idleCount);
            return buffer;
        }
        Interlocked.Add(ref _liveBytes, Chunk);
        return BlockBuffer.Create(_kind, Chunk);
    }

    public void Return(BlockBuffer buffer)
    {
        if (Interlocked.Increment(ref _idleCount) <= MaxIdle) _idle.Add(buffer);
        else
        {
            Interlocked.Decrement(ref _idleCount);
            Free(buffer);
        }
        _room.Release();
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
        while (_idle.TryTake(out var buffer))
        {
            Interlocked.Decrement(ref _idleCount);
            Free(buffer);
        }
    }

    private void Free(BlockBuffer buffer)
    {
        buffer.Free();
        Interlocked.Add(ref _liveBytes, -Chunk);
    }
}
