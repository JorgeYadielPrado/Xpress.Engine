using System.Collections.Concurrent;

namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// Búferes de bloque de un presupuesto de RAM (<see cref="RamBudget.Pool"/>). Sustituye a
/// <c>ArrayPool.Shared</c>, que se quedaba con los arrays de 7 MB (por núcleo) y no los soltaba: tras
/// copiar varios GB el proceso seguía ocupándolos.
/// <para>Se guardan por clases de tamaño (potencia de dos hasta el trozo): se reutilizan también los
/// finales de fichero y los ficheros pequeños, así no se genera basura LOH por fichero. El
/// presupuesto reserva el tamaño real del búfer (<see cref="CapacityFor"/>), no solo los bytes
/// leídos, para que una cola de ficheros pequeños no multiplique la memoria real.</para>
/// <para>En reposo, <see cref="Clear"/> lo suelta todo.</para>
/// <para>Con <see cref="BlockMemory.Native"/> los búferes son memoria nativa (<see cref="NativeBuffer"/>):
/// <see cref="Clear"/> los libera en el acto y no hace falta forzar el GC.</para>
/// </summary>
internal sealed class BlockPool
{
    private readonly int _chunk;
    private readonly ConcurrentDictionary<int, ConcurrentBag<BlockBuffer>> _free = new();

    public BlockPool(long chunk, BlockMemory memory = BlockMemory.Managed)
    {
        if (chunk <= 0 || chunk > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(chunk));
        _chunk = (int)chunk;
        Memory = memory;
    }

    /// <summary>Dónde viven sus búferes.</summary>
    public BlockMemory Memory { get; }

    /// <summary>Se usó desde el último <see cref="Clear"/>: hay memoria que devolver al sistema.</summary>
    public bool Used => Volatile.Read(ref _used) != 0;
    private int _used;

    /// <summary>Búferes libres guardados (de cualquier clase).</summary>
    public int Retained => _free.Values.Sum(b => b.Count);

    /// <summary>Bytes que ocupan los búferes libres guardados.</summary>
    public long RetainedBytes => _free.Sum(e => (long)e.Key * e.Value.Count);

    /// <summary>Búferes de tamaño trozo completo creados desde el último <see cref="Clear"/> (para tests).</summary>
    public int Allocated => Volatile.Read(ref _allocated);
    private int _allocated;

    /// <summary>Búferes nativos vivos (alquilados o guardados) sin liberar todavía.</summary>
    public int NativeLive => Volatile.Read(ref _nativeLive);
    private int _nativeLive;

    /// <summary>Bytes nativos vivos (alquilados o guardados) sin liberar todavía.</summary>
    public long NativeLiveBytes => Interlocked.Read(ref _nativeLiveBytes);
    private long _nativeLiveBytes;

    /// <summary>
    /// Tamaño del búfer que se usará para <paramref name="size"/> bytes: la potencia de dos
    /// siguiente, sin pasar del trozo. Los que no caben en el trozo se alquilan a su tamaño.
    /// </summary>
    public int CapacityFor(int size)
    {
        if (size <= 0) return 1;
        if (size >= _chunk) return size;
        var capacity = 1;
        while (capacity < size) capacity <<= 1;
        return Math.Min(capacity, _chunk);
    }

    public BlockBuffer Rent(int size)
    {
        Volatile.Write(ref _used, 1);
        var capacity = CapacityFor(size);
        if (capacity <= _chunk && _free.TryGetValue(capacity, out var bag) && bag.TryTake(out var buffer))
            return buffer;
        if (capacity == _chunk) Interlocked.Increment(ref _allocated);
        if (Memory == BlockMemory.Managed)
            return new BlockBuffer(GC.AllocateUninitializedArray<byte>(capacity), null);
        var native = new NativeBuffer(capacity);
        Interlocked.Increment(ref _nativeLive);
        Interlocked.Add(ref _nativeLiveBytes, capacity);
        return new BlockBuffer(native.Memory, native);
    }

    public void Return(BlockBuffer buffer)
    {
        // Lo que no cabe en el trozo no se guarda (no debería existir: el lector nunca pide más).
        if (buffer.Length <= 0 || buffer.Length > _chunk)
        {
            Free(buffer);
            return;
        }
        // Vuelve a haber memoria guardada: el reposo (o el siguiente mantenimiento) debe soltarla,
        // aunque el pool se hubiera vaciado mientras este búfer aún se estaba usando.
        Volatile.Write(ref _used, 1);
        _free.GetOrAdd(buffer.Length, _ => []).Add(buffer);
    }

    /// <summary>
    /// Suelta todo lo guardado. Se vacían las bolsas sin quitarlas: un <see cref="Return"/> a la vez
    /// deja su búfer en una bolsa que sigue en el pool (con nativos, nunca se pierde sin liberar).
    /// </summary>
    public void Clear()
    {
        Volatile.Write(ref _used, 0);
        Volatile.Write(ref _allocated, 0);
        foreach (var bag in _free.Values)
            while (bag.TryTake(out var buffer)) Free(buffer);
    }

    /// <summary>
    /// Devuelve al sistema la memoria ya soltada. Los arrays grandes solo se liberan con una
    /// recolección completa, que en reposo no llega sola (equivale al FullFlushMemory del Copier).
    /// Los nativos ya se liberaron en <see cref="Clear"/>: con trabajo en curso no se toca el GC; en
    /// reposo (<paramref name="idle"/>) basta una recolección normal para lo demás del motor
    /// (transferencias y listas ya cerradas), sin compactar.
    /// </summary>
    public static void ReleaseToSystem(BlockMemory memory, bool idle)
    {
        if (memory == BlockMemory.Managed)
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        else if (idle)
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
    }

    private void Free(BlockBuffer buffer)
    {
        if (buffer.Native is not { } native) return;
        native.Free();
        Interlocked.Decrement(ref _nativeLive);
        Interlocked.Add(ref _nativeLiveBytes, -native.Length);
    }
}
