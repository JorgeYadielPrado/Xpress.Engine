using System.Buffers;
using System.Runtime.InteropServices;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>El búfer de un trozo: un array del runtime o memoria nativa (<see cref="BlockMemory"/>).</summary>
internal abstract class BlockBuffer
{
    public abstract Memory<byte> Memory { get; }

    /// <summary>Se devuelve al sistema (nativo) o se suelta al recolector (gestionado). Una sola vez.</summary>
    public abstract void Free();

    public static BlockBuffer Create(BlockMemory kind, int size) =>
        kind == BlockMemory.Native ? new NativeBlockBuffer(size) : new ManagedBlockBuffer(size);
}

internal sealed class ManagedBlockBuffer(int size) : BlockBuffer
{
    /// <summary>Alineado: sin caché se escribe tal cual, sin copiarlo antes.</summary>
    public override Memory<byte> Memory { get; } = AlignedBuffer.Allocate(size);

    public override void Free()
    {
        // Sin referencias, el recolector lo recoge.
    }
}

/// <summary>Memoria nativa alineada a 4 KB, fuera del recolector: al soltarla vuelve al sistema en el acto.</summary>
internal sealed unsafe class NativeBlockBuffer : BlockBuffer
{
    private const int Alignment = 4096;
    private readonly Manager _manager;

    public NativeBlockBuffer(int size) => _manager = new Manager(size);

    public override Memory<byte> Memory => _manager.Memory;

    public override void Free() => ((IDisposable)_manager).Dispose();

    private sealed class Manager : MemoryManager<byte>
    {
        private readonly int _size;
        private void* _pointer;

        public Manager(int size)
        {
            _size = size;
            _pointer = NativeMemory.AlignedAlloc((nuint)size, Alignment);
        }

        public override Span<byte> GetSpan() =>
            _pointer is null ? throw new ObjectDisposedException(nameof(NativeBlockBuffer)) : new Span<byte>(_pointer, _size);

        public override MemoryHandle Pin(int elementIndex = 0) => new((byte*)_pointer + elementIndex);

        public override void Unpin()
        {
            // Memoria nativa: no se mueve, no hay nada que soltar.
        }

        protected override void Dispose(bool disposing)
        {
            if (_pointer is null) return;
            NativeMemory.AlignedFree(_pointer);
            _pointer = null;
        }
    }
}
