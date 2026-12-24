using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy;

/// <summary>
/// Memoria alineada para escribir sin caché. Lo que ya viene alineado (los trozos del motor, salvo el último) se escribe tal
/// cual; lo demás se copia aquí y se rellena con ceros. Uno por fichero: sus escrituras van una tras otra.
/// </summary>
internal sealed class AlignedBuffer
{
    private Memory<byte> _own;

    public static long RoundUp(long value) => (value + IDiskFiles.Alignment - 1) / IDiskFiles.Alignment * IDiskFiles.Alignment;

    public ReadOnlyMemory<byte> Align(ReadOnlyMemory<byte> data)
    {
        if (data.Length % IDiskFiles.Alignment == 0 && IsAligned(data))
        {
            return data;
        }

        var length = (int)RoundUp(data.Length);
        if (_own.Length < length)
        {
            _own = Allocate(length);
        }

        data.CopyTo(_own);
        _own.Span[data.Length..length].Clear();
        return _own[..length];
    }

    /// <summary>Un búfer que empieza en una dirección alineada y no se mueve.</summary>
    public static Memory<byte> Allocate(int size)
    {
        var array = GC.AllocateUninitializedArray<byte>(size + IDiskFiles.Alignment, pinned: true);
        return array.AsMemory((int)((IDiskFiles.Alignment - AddressOf(array) % IDiskFiles.Alignment) % IDiskFiles.Alignment), size);
    }

    private static bool IsAligned(ReadOnlyMemory<byte> data) => AddressOf(data) % IDiskFiles.Alignment == 0;

    // Si la memoria se puede mover, alineada ahora no dice nada; pero la del motor está fija, y la escritura la fija igual.
    private static unsafe long AddressOf(ReadOnlyMemory<byte> data)
    {
        using var pin = data.Pin();
        return (long)pin.Pointer;
    }
}
