using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Dispatch;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// El lector compartido de un volumen (<see cref="ReadShared"/>): lee un fichero una sola vez y reparte
/// cada trozo, por referencia, a un carril por destino. Cada carril lo escribe su destino en su turno.
/// Cuánta RAM usa y cuánto cabe en cada carril ya lo decidió el reparto antes de empezar
/// (<c>ReadRamRules</c>): el lector solo gasta su reserva y solo espera a sus carriles. Con poca RAM libre
/// en el sistema, espera además a que sus carriles suelten lo que tienen. Si un carril falla, sigue
/// vaciándose y el lector deja de darle trozos.
/// </summary>
internal sealed class SharedReadWorker(PipelineContext io, BlockPool pool)
{
    /// <summary>Cada cuánto se vuelve a mirar la RAM libre mientras falta: la única espera por sondeo del motor.</summary>
    internal static readonly TimeSpan FreeRamPoll = TimeSpan.FromMilliseconds(100);

    public void Register(Routes routes) => routes.Effect<ReadShared>(Start);

    private void Start(ReadShared read)
    {
        var lanes = read.Lanes.Select(spec => new Lane(spec, spec.Capacity)).ToList();
        // Cada carril se encadena ya (en el hilo del coordinador), en el orden en que se repartió.
        foreach (var lane in lanes)
        {
            var token = io.Tokens.Open(lane.Spec.Id, lane.Spec.Target);
            io.Chains.Then(lane.Spec.Target, () => WriteLaneAsync(lane, read.Length, token));
        }
        pool.ReadStarted();
        io.Chains.Track(ReadAsync(read, lanes, new ReadBudget(read.Budget)));
    }

    private async Task ReadAsync(ReadShared read, List<Lane> lanes, ReadBudget budget)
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
                await WaitForFreeRamAsync(budget, read.KeepFreeRam).ConfigureAwait(false);
                var block = await Block.RentAsync(pool, budget, io.Closing).ConfigureAwait(false);
                var got = await ReadBlockAsync(source, read.Source, block, offset, size).ConfigureAwait(false);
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
            io.Inbox.Post(new SharedReadDone(read.Volume));
        }
    }

    /// <summary>
    /// Con menos RAM libre en el sistema que la reserva y trozos suyos aún en carriles, espera a que los
    /// suelten. Sin nada suyo en uso no espera: así siempre avanza, aunque sea de trozo en trozo.
    /// </summary>
    private async Task WaitForFreeRamAsync(ReadBudget budget, long keepFree)
    {
        if (keepFree <= 0) return;
        while (budget.InUse > 0 && io.Memory.AvailableRam() is long free && free < keepFree)
            await Task.Delay(FreeRamPoll, io.Time, io.Closing).ConfigureAwait(false);
    }

    private async Task<int> ReadBlockAsync(Microsoft.Win32.SafeHandles.SafeFileHandle source, string path, Block block, long offset, int size)
    {
        try
        {
            await io.BeforeReadAsync(path, size).ConfigureAwait(false);
            var got = await RandomAccess.ReadAsync(source, block.Space[..size], offset, io.Closing).ConfigureAwait(false);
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
                await lane.PublishAsync(block, io.Closing).ConfigureAwait(false);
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
    private async Task WriteLaneAsync(Lane lane, long expected, CancellationToken token)
    {
        var spec = lane.Spec;
        string? part = null;
        try
        {
            token.ThrowIfCancellationRequested();
            if (!Directory.Exists(spec.Root)) throw new ReasonException(ReasonCode.TargetDisconnected);
            Directory.CreateDirectory(Path.GetDirectoryName(spec.Destination)!);
            part = PartFile.For(spec.Destination);
            var order = new SequentialWrite(expected);
            using (var output = PartFile.Create(part))
            {
                long unflushed = 0;
                await foreach (var block in lane.ReadAllAsync(token).ConfigureAwait(false))
                {
                    try
                    {
                        order.Next(block.Offset, block.Length);
                        await io.BeforeWriteAsync(spec.Target, block.Length).ConfigureAwait(false);
                        await RandomAccess.WriteAsync(output, block.Data, block.Offset, token).ConfigureAwait(false);
                    }
                    finally { block.Release(); }
                    unflushed += block.Length;
                    if (unflushed < PartFile.FlushEvery) continue;
                    unflushed = 0;
                    PartFile.Flush(output);
                }
                order.Complete();
                PartFile.Flush(output);
            }
            PartFile.Seal(part, spec.Destination, expected, lane.SourceStamp);
            io.Tokens.Close(spec.Id);
            io.Inbox.Post(new WriteFinished(spec.Id, expected));
        }
        catch (Exception e) when (AttemptErrors.IsExpected(e))
        {
            // El carril se sigue vaciando aparte hasta que el lector lo cierre: este destino no espera a
            // que el lector acabe el fichero para los demás (una pausa vuelve a la cola al momento).
            io.Chains.Track(lane.AbandonAsync());
            PartFile.Discard(part);
            io.Tokens.Close(spec.Id);
            io.Inbox.Post(AttemptErrors.Of(spec.Id, e, io.Closing));
        }
    }
}
