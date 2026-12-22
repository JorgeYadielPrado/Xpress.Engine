using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Dispatch;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// El lector compartido de un volumen (<see cref="ReadShared"/>): lee un fichero una sola vez y reparte
/// cada trozo, por referencia, a un carril por destino. Cada carril lo escribe su destino en su turno.
/// Cuánta RAM usa y cuánto cabe en cada carril ya lo decidió el reparto antes de empezar
/// (<c>ReadRamRules</c>): el lector solo gasta su reserva y solo espera a sus carriles. Si un carril falla, sigue
/// vaciándose y el lector deja de darle trozos.
/// </summary>
internal sealed class SharedReadWorker(PipelineContext io, BlockPool pool)
{
    public void Register(Routes routes) => routes.Effect<ReadShared>(Start);

    private void Start(ReadShared read)
    {
        var lanes = read.Lanes.Select(spec => new Lane(spec, spec.Capacity)).ToList();
        // Cada carril se encadena ya (en el hilo del coordinador), en el orden en que se repartió.
        foreach (var lane in lanes)
        {
            var token = io.Tokens.Open(lane.Spec.Id, lane.Spec.Target);
            io.Chains.Then(lane.Spec.Target, () => WriteLaneAsync(lane, read, token));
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
            var guard = io.Guard;
            var device = io.Devices.At(read.Source);
            stamp = await guard.RunAsync(() => device.Files.Look(read.Source)?.LastWriteUtc ?? default).ConfigureAwait(false);
            using var source = await guard.RunAsync(() => device.Reader.Open(read.Source), late => late.Dispose()).ConfigureAwait(false);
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
            var now = await guard.RunAsync(() => device.Files.Look(read.Source)).ConfigureAwait(false);
            if (now?.Length != read.Length || (now?.LastWriteUtc ?? default) != stamp) throw new ReasonException(ReasonCode.SourceChanged);
        }
        catch (Exception e) when (AttemptErrors.IsExpected(e))
        {
            failure = read.Original is null || io.Closing.IsCancellationRequested ? e : new ReasonException(ReasonCode.HelperMismatch);
        }
        finally
        {
            foreach (var lane in lanes) lane.Close(read.Original ?? stamp, failure);
            pool.ReadEnded();
            io.Inbox.Post(new SharedReadDone(read.Id, Failed: failure is not null));
        }
    }

    /// <summary>
    /// Con la RAM limitada y menos libre en el sistema que la reserva, espera a que sus carriles suelten lo que tienen: sigue
    /// en cuanto lo sueltan, sin dormirse. Sin nada suyo en uso no espera: siempre avanza, aunque sea de trozo en trozo.
    /// </summary>
    private async Task WaitForFreeRamAsync(ReadBudget budget, long keepFree)
    {
        while (keepFree > 0)
        {
            var next = budget.NextReturn;
            if (budget.InUse == 0 || io.Memory.AvailableRam() is not long free || free >= keepFree) return;
            await next.WaitAsync(io.Closing).ConfigureAwait(false);
        }
    }

    private async Task<int> ReadBlockAsync(IOpenFile source, string path, Block block, long offset, int size)
    {
        try
        {
            // Si la lectura se abandona, el trozo lo suelta ella al volver: aún escribe en él.
            var got = await io.Guard.RunAsync(ReadIntoAsync(source, path, block, offset, size), _ => Drop(block)).ConfigureAwait(false);
            if (got == 0) throw new ReasonException(ReasonCode.SourceChanged);   // el origen encogió
            block.Filled(offset, got);
            return got;
        }
        catch (AbandonedException)
        {
            throw;
        }
        catch
        {
            Drop(block);
            throw;
        }
    }

    private async Task<int> ReadIntoAsync(IOpenFile source, string path, Block block, long offset, int size)
    {
        await io.BeforeReadAsync(path, size).ConfigureAwait(false);
        return await source.ReadAsync(block.Space[..size], offset, io.Closing).ConfigureAwait(false);
    }

    private static void Drop(Block block)
    {
        block.SetReferences(1);
        block.Release();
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

    /// <summary>Escribe lo que llega por el carril y, si llegó entero y bien, le da su nombre.</summary>
    private async Task WriteLaneAsync(Lane lane, ReadShared read, CancellationToken token)
    {
        var spec = lane.Spec;
        var to = new FileAddress(spec.Id, spec.Target, spec.Root, spec.Destination);
        FileWriting? writing = null;
        try
        {
            token.ThrowIfCancellationRequested();
            writing = new FileWriting(io, to, read.Length);
            await writing.StartAsync().ConfigureAwait(false);
            await foreach (var block in lane.ReadAllAsync(token).ConfigureAwait(false))
            {
                try
                {
                    await writing.WriteAsync(block.Data, block.Offset, token, late: block.Release).ConfigureAwait(false);
                }
                catch (AbandonedException)
                {
                    throw;   // aún se está escribiendo: el trozo se suelta cuando vuelva
                }
                catch
                {
                    block.Release();
                    throw;
                }
                var bytes = block.Length;
                block.Release();
                io.Inbox.Post(new LaneWrote(spec.Id, bytes));
                await writing.SecureIfDueAsync().ConfigureAwait(false);
            }
            await writing.FinishAsync().ConfigureAwait(false);
            await writing.SealAsync(lane.SourceStamp).ConfigureAwait(false);
        }
        catch (Exception e) when (AttemptErrors.IsExpected(e))
        {
            // El carril se sigue vaciando aparte hasta que el lector lo cierre: este destino no espera a
            // que el lector acabe el fichero para los demás (una pausa vuelve a la cola al momento).
            io.Chains.Track(lane.AbandonAsync());
            FileWriting.Failed(io, to, writing, read.Source, e);
        }
    }
}
