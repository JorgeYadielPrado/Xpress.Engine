using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Platforms;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// Un destino aislado copia un fichero con su propio lector, su trozo y su RAM (<see cref="CopyIsolated"/>): lee por delante
/// mientras escribe, sin frenar a nadie. Todo va por trozos y se asegura, también lo pequeño. En pausa se queda en el mismo
/// byte.
/// </summary>
internal sealed class IsolatedWorker(PipelineContext io, IPages? pages)
{
    private readonly FileReading _reading = new(io);
    private readonly LaneWriting _writing = new(io);

    public void Register(Routes routes) => routes.Effect<CopyIsolated>(copy =>
    {
        var chunks = (int)Math.Min(int.MaxValue, copy.How.MaxRam / copy.How.Chunk);
        var spec = new LaneSpec(copy.Id, copy.Target, copy.Root, copy.Destination, chunks, copy.Write);
        var lane = new Lane(spec, io.Chains.Of(copy.Target), io.Tokens.Open(copy.Id, copy.Target));
        // Su lector vive lo que dura el fichero, y sus búferes con él: de uno pequeño no se pide un trozo entero.
        var chunk = (int)Math.Clamp(AlignedBuffer.RoundUp(copy.Length), 1, copy.How.Chunk);
        io.Chains.Then(copy.Target, () => Task.WhenAll(
            _reading.RunAsync(new ReadOrder(copy.Source, copy.Length, [lane], new BlockPool(chunk, pages), new ReadBudget(chunks))),
            _writing.RunAsync(lane, copy.Source, copy.Length)));
    });
}
