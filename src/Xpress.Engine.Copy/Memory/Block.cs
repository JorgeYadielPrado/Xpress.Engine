namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// Un trozo leído del origen, compartido por referencia entre varios destinos.
/// El contador se fija ANTES de entregarlo; el último que lo suelta lo devuelve al pool.
/// </summary>
internal sealed class Block
{
    private readonly BlockBuffer _buffer;
    private readonly RamBudget _budget;
    private readonly long _reserved;
    private int _refs;
    private int _uses = 1;

    private Block(BlockBuffer buffer, int length, long offset, RamBudget budget, long reserved)
    {
        _buffer = buffer;
        Length = length;
        Offset = offset;
        _budget = budget;
        _reserved = reserved;
    }

    public int Length { get; }
    public long Offset { get; }
    public ReadOnlyMemory<byte> Data => _buffer.Memory[..Length];

    /// <summary>Alquila un buffer ya reservado en el presupuesto y lo rellena desde el origen.</summary>
    /// <remarks>
    /// Quien llama debe haber reservado <c>budget.Pool.CapacityFor(size)</c> bytes (el tamaño real
    /// del búfer), no <paramref name="size"/>: aquí se devuelve esa misma capacidad al presupuesto.
    /// </remarks>
    public static async ValueTask<Block> ReadAsync(
        Microsoft.Win32.SafeHandles.SafeFileHandle source, long offset, int size, RamBudget budget, CancellationToken ct)
    {
        var buffer = budget.Pool.Rent(size);
        try
        {
            var read = await RandomAccess.ReadAsync(source, buffer.Memory[..size], offset, ct).ConfigureAwait(false);
            if (read <= 0)
                throw new ReasonIOException(ReasonCode.SourceTruncated);
            return new Block(buffer, read, offset, budget, buffer.Length);
        }
        catch
        {
            budget.Pool.Return(buffer);
            budget.Return(buffer.Length);
            throw;
        }
    }

    /// <summary>Cuántos destinos deben escribirlo. Se llama antes de publicarlo.</summary>
    public void SetReferences(int count)
    {
        if (count < 1) throw new ArgumentOutOfRangeException(nameof(count));
        Volatile.Write(ref _refs, count);
    }

    /// <summary>
    /// La E/S aún usa el búfer (una escritura que puede quedar abandonada): no vuelve al pool hasta
    /// <see cref="EndUse"/>, aunque los destinos ya lo hayan soltado. La reserva del presupuesto no
    /// espera (se devuelve con el último <see cref="Release"/>): un disco colgado no deja la RAM
    /// contable ocupada, solo su búfer, uno por operación abandonada.
    /// </summary>
    public void BeginUse()
    {
        if (Volatile.Read(ref _refs) <= 0 || Interlocked.Increment(ref _uses) <= 1)
            throw Texts.Current.Error(m => new InvalidOperationException(m), MessageCode.BlockOverReleased);
    }

    /// <summary>La E/S terminó con el búfer (ver <see cref="BeginUse"/>).</summary>
    public void EndUse() => Unuse();

    public void Release()
    {
        var left = Interlocked.Decrement(ref _refs);
        if (left == 0)
        {
            _budget.Return(_reserved);
            Unuse();
        }
        else if (left < 0)
        {
            throw Texts.Current.Error(m => new InvalidOperationException(m), MessageCode.BlockOverReleased);
        }
    }

    // Usos del búfer: 1 por los destinos (todos juntos) más uno por cada E/S en curso.
    private void Unuse()
    {
        var left = Interlocked.Decrement(ref _uses);
        if (left == 0) _budget.Pool.Return(_buffer);
        else if (left < 0) throw Texts.Current.Error(m => new InvalidOperationException(m), MessageCode.BlockOverReleased);
    }
}
