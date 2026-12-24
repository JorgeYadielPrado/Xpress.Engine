using System.Buffers;
using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy.Features.Pipeline;

/// <summary>El búfer de un trozo: un array del runtime o memoria nativa (<see cref="BlockMemory"/>).</summary>
internal abstract class BlockBuffer
{
    public abstract Memory<byte> Memory { get; }

    /// <summary>Se devuelve al sistema (nativo) o se suelta al recolector (gestionado). Una sola vez.</summary>
    public abstract void Free();

    /// <param name="pages">De dónde sale la nativa; null, del runtime.</param>
    public static BlockBuffer Create(IPages? pages, int size) => pages is null ? new ManagedBlockBuffer(size) : new NativeBlockBuffer(pages, size);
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

/// <summary>Memoria del sistema (<see cref="IPages"/>), fuera del recolector: al soltarla vuelve al sistema en el acto.</summary>
internal sealed class NativeBlockBuffer(IPages pages, int size) : BlockBuffer
{
    private readonly Pages _pages = new(pages, size);

    public override Memory<byte> Memory => _pages.Memory;

    public override void Free() => ((IDisposable)_pages).Dispose();

    private sealed unsafe class Pages(IPages system, int size) : MemoryManager<byte>
    {
        private nint _pointer = system.TakePages(size);

        public override Span<byte> GetSpan() =>
            _pointer == 0 ? throw new ObjectDisposedException(nameof(NativeBlockBuffer)) : new Span<byte>((void*)_pointer, size);

        public override MemoryHandle Pin(int elementIndex = 0) => new((byte*)_pointer + elementIndex);

        public override void Unpin()
        {
            // Memoria nativa: no se mueve, no hay nada que soltar.
        }

        protected override void Dispose(bool disposing)
        {
            if (Interlocked.Exchange(ref _pointer, 0) is not 0 and var pages)
            {
                system.ReturnPages(pages, size);
            }
        }
    }
}
