namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// Un trozo leído, compartido por referencia entre los carriles que lo escriben. Sus referencias se
/// fijan antes de publicarlo; cada carril lo suelta exactamente una vez y el último lo devuelve al pool.
/// </summary>
internal sealed class Block
{
    private readonly BlockPool _pool;
    private readonly byte[] _buffer;
    private int _references;

    public Block(BlockPool pool)
    {
        _pool = pool;
        _buffer = pool.Rent();
    }

    public int Length { get; private set; }

    public long Offset { get; private set; }

    public Memory<byte> Space => _buffer.AsMemory();

    public ReadOnlyMemory<byte> Data => _buffer.AsMemory(0, Length);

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
        if (left == 0) _pool.Return(_buffer);
        else if (left < 0) throw new InvalidOperationException(nameof(Block));   // error de programación: soltado de más
    }
}
