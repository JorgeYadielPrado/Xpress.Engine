namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// Un trozo leído, compartido por referencia entre los carriles que lo escriben. Sus referencias se
/// fijan antes de publicarlo; cada carril lo suelta exactamente una vez y el último lo devuelve al pool.
/// </summary>
internal sealed class Block
{
    private readonly BlockPool _pool;
    private readonly ReadBudget _budget;
    private readonly BlockBuffer _buffer;
    private int _references;

    private Block(BlockPool pool, ReadBudget budget, BlockBuffer buffer)
    {
        _pool = pool;
        _budget = budget;
        _buffer = buffer;
    }

    /// <summary>Un trozo vacío a cuenta de la RAM de su lectura; con ella gastada, espera a sus carriles.</summary>
    public static async ValueTask<Block> RentAsync(BlockPool pool, ReadBudget budget, CancellationToken cancellationToken)
    {
        await budget.TakeAsync(cancellationToken).ConfigureAwait(false);
        return new Block(pool, budget, pool.Rent());
    }

    public int Length { get; private set; }

    public long Offset { get; private set; }

    public Memory<byte> Space => _buffer.Memory;

    public ReadOnlyMemory<byte> Data => _buffer.Memory[..Length];

    /// <summary>Lo leído: su tamaño y su posición en el fichero.</summary>
    public void Filled(long offset, int length)
    {
        Offset = offset;
        Length = length;
    }

    /// <summary>Cuántos lo van a soltar. Siempre antes de publicarlo.</summary>
    public void SetReferences(int count) => Volatile.Write(ref _references, count);

    public void Release()
    {
        var left = Interlocked.Decrement(ref _references);
        if (left == 0)
        {
            _pool.Return(_buffer);
            _budget.Give();
        }
        else if (left < 0) throw new InvalidOperationException(nameof(Block));   // error de programación: soltado de más
    }
}
