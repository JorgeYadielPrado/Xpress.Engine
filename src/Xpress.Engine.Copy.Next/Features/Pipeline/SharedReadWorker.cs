using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Dispatch;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// El lector compartido de un volumen (<see cref="ReadShared"/>): lee un fichero una sola vez y reparte
/// cada trozo, por referencia, a un carril por destino. Cada carril lo escribe su destino en su turno.
/// Un carril tiene sitio para <see cref="EngineOptions.TargetRam"/>: lleno, el lector espera a ese
/// destino (la RAM es predecible); por eso el reparto no mete en la lectura a un destino que ya la
/// tiene llena. Si un carril falla, sigue vaciándose y el lector deja de darle trozos.
/// </summary>
internal sealed class SharedReadWorker(IInbox inbox, TargetChains chains, BlockPool pool, int laneCapacity, CancellationToken closing)
{
    /// <summary>Cuántos trozos caben en un carril: la RAM por destino entre el trozo compartido, al menos uno.</summary>
    public static int CapacityFor(EngineOptions options) => (int)Math.Clamp(options.TargetRam / options.SharedChunk, 1, int.MaxValue);

    public void Register(Routes routes) => routes.Effect<ReadShared>(Start);

    private void Start(ReadShared read)
    {
        var lanes = read.Lanes.Select(spec => new Lane(spec, laneCapacity)).ToList();
        // Cada carril se encadena ya (en el hilo del coordinador), en el orden en que se repartió.
        foreach (var lane in lanes) chains.Then(lane.Spec.Target, () => WriteLaneAsync(lane, read.Length));
        pool.ReadStarted();
        chains.Track(ReadAsync(read, lanes));
    }

    private async Task ReadAsync(ReadShared read, List<Lane> lanes)
    {
        await Task.Yield();   // fuera del hilo del coordinador
        Exception? failure = null;
        var stamp = default(DateTime);
        try
        {
            stamp = new FileInfo(read.Source).LastWriteTimeUtc;
            using var source = File.OpenHandle(read.Source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);
            for (long offset = 0; offset < read.Length;)
            {
                var live = lanes.Where(l => l.Alive).ToList();
                if (live.Count == 0) break;
                var size = (int)Math.Min(pool.Chunk, read.Length - offset);
                var block = new Block(pool);
                var got = await ReadBlockAsync(source, block, offset, size).ConfigureAwait(false);
                block.SetReferences(live.Count);
                await PublishAsync(block, live).ConfigureAwait(false);
                offset += got;
            }
            if (new FileInfo(read.Source) is var now && (now.Length != read.Length || now.LastWriteTimeUtc != stamp))
                throw new ReasonException(ReasonCode.SourceChanged);
        }
        catch (Exception e) when (AttemptErrors.IsExpected(e))
        {
            failure = e;
        }
        finally
        {
            foreach (var lane in lanes) lane.Close(stamp, failure);
            pool.ReadEnded();
            inbox.Post(new SharedReadDone(read.Volume));
        }
    }

    private async Task<int> ReadBlockAsync(Microsoft.Win32.SafeHandles.SafeFileHandle source, Block block, long offset, int size)
    {
        try
        {
            var got = await RandomAccess.ReadAsync(source, block.Space[..size], offset, closing).ConfigureAwait(false);
            if (got == 0) throw new ReasonException(ReasonCode.SourceChanged);   // el origen encogió
            block.Filled(offset, got);
            return got;
        }
        catch
        {
            block.SetReferences(1);
            block.Release();
            throw;
        }
    }

    /// <summary>Da el trozo a cada carril vivo; si se corta a mitad, suelta las referencias no entregadas.</summary>
    private async Task PublishAsync(Block block, List<Lane> live)
    {
        var given = 0;
        try
        {
            foreach (var lane in live)
            {
                await lane.PublishAsync(block, closing).ConfigureAwait(false);
                given++;
            }
        }
        catch
        {
            for (var i = given; i < live.Count; i++) block.Release();
            throw;
        }
    }

    /// <summary>Escribe lo que llega por el carril a un parcial y, si llegó entero y bien, lo sella.</summary>
    private async Task WriteLaneAsync(Lane lane, long expected)
    {
        var spec = lane.Spec;
        string? part = null;
        try
        {
            closing.ThrowIfCancellationRequested();
            if (!Directory.Exists(spec.Root)) throw new ReasonException(ReasonCode.TargetDisconnected);
            Directory.CreateDirectory(Path.GetDirectoryName(spec.Destination)!);
            part = PartFile.For(spec.Destination);
            using (var output = PartFile.Create(part))
            {
                long unflushed = 0;
                await foreach (var block in lane.ReadAllAsync(closing).ConfigureAwait(false))
                {
                    try { await RandomAccess.WriteAsync(output, block.Data, block.Offset, closing).ConfigureAwait(false); }
                    finally { block.Release(); }
                    unflushed += block.Length;
                    if (unflushed < PartFile.FlushEvery) continue;
                    unflushed = 0;
                    PartFile.Flush(output);
                }
                PartFile.Flush(output);
            }
            PartFile.Seal(part, spec.Destination, expected, lane.SourceStamp);
            inbox.Post(new WriteFinished(spec.Id, expected));
        }
        catch (Exception e) when (AttemptErrors.IsExpected(e))
        {
            await lane.AbandonAsync().ConfigureAwait(false);
            PartFile.Discard(part);
            inbox.Post(AttemptErrors.Of(spec.Id, e, closing));
        }
    }
}
