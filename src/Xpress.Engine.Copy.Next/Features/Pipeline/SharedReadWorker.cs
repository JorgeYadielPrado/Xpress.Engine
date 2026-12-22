using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Connection;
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
internal sealed class SharedReadWorker(PipelineContext io, BlockPool pool, AttemptErrors errors)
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
            var guard = io.Guard;
            stamp = await guard.RunAsync(() => new FileInfo(read.Source).LastWriteTimeUtc).ConfigureAwait(false);
            using var source = await guard.RunAsync(
                () => File.OpenHandle(read.Source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan),
                handle => handle.Dispose()).ConfigureAwait(false);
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
            var (length, written) = await guard.RunAsync(() => new FileInfo(read.Source) is var now ? (now.Length, now.LastWriteTimeUtc) : default).ConfigureAwait(false);
            if (length != read.Length || written != stamp) throw new ReasonException(ReasonCode.SourceChanged);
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

    private async Task<int> ReadIntoAsync(Microsoft.Win32.SafeHandles.SafeFileHandle source, string path, Block block, long offset, int size)
    {
        await io.BeforeReadAsync(path, size).ConfigureAwait(false);
        return await RandomAccess.ReadAsync(source, block.Space[..size], offset, io.Closing).ConfigureAwait(false);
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

    /// <summary>Escribe lo que llega por el carril a un parcial y, si llegó entero y bien, lo sella.</summary>
    private async Task WriteLaneAsync(Lane lane, long expected, CancellationToken token)
    {
        var spec = lane.Spec;
        var guard = io.Guard;
        string? part = null;
        try
        {
            token.ThrowIfCancellationRequested();
            await guard.RunAsync(() =>
            {
                if (!io.Devices.RootExists(spec.Root)) throw new ReasonException(ReasonCode.TargetDisconnected);
                io.Folders.Enter(spec.Destination);
            }).ConfigureAwait(false);
            part = PartFiles.For(spec.Destination);
            var thisPart = part;
            var order = new SequentialWrite(expected);
            using (var output = await guard.RunAsync(() => PartFiles.Create(thisPart), handle =>
            {
                handle.Dispose();
                io.Parts.Discard(thisPart);
            }).ConfigureAwait(false))
            {
                long unflushed = 0;
                await foreach (var block in lane.ReadAllAsync(token).ConfigureAwait(false))
                {
                    await WriteBlockAsync(spec, output, block, order, thisPart, token).ConfigureAwait(false);
                    unflushed += block.Length;
                    if (unflushed < io.Parts.FlushEvery) continue;
                    unflushed = 0;
                    await io.FlushAsync(spec.Target, output).ConfigureAwait(false);
                }
                order.Complete();
                await io.FlushAsync(spec.Target, output).ConfigureAwait(false);
            }
            await guard.RunAsync(() => PartFiles.Seal(thisPart, spec.Destination, expected, lane.SourceStamp), () => io.Parts.Discard(thisPart)).ConfigureAwait(false);
            io.Tokens.Close(spec.Id);
            io.Inbox.Post(new WriteFinished(spec.Id, expected));
        }
        catch (Exception e) when (AttemptErrors.IsExpected(e))
        {
            // El carril se sigue vaciando aparte hasta que el lector lo cierre: este destino no espera a
            // que el lector acabe el fichero para los demás (una pausa vuelve a la cola al momento).
            io.Chains.Track(lane.AbandonAsync());
            if (io.Parts.Discard(part)) io.Inbox.Post(new PartLeft(spec.Target, part!));
            io.Tokens.Close(spec.Id);
            io.Inbox.Post(errors.Of(spec.Id, e, io.Closing));
        }
    }

    /// <summary>
    /// Escribe un trozo en su sitio, con plazo, y lo suelta. Si la escritura se abandona, el trozo lo suelta
    /// ella al volver (aún lee de él) y quita el parcial.
    /// </summary>
    private async Task WriteBlockAsync(LaneSpec spec, Microsoft.Win32.SafeHandles.SafeFileHandle output, Block block, SequentialWrite order, string part, CancellationToken token)
    {
        using var asks = io.Meter.Asks(spec.Target);
        Task writing;
        try
        {
            order.Next(block.Offset, block.Length);
            writing = WriteIntoAsync(spec.Target, output, block, token);
        }
        catch
        {
            block.Release();
            throw;
        }
        try
        {
            await io.Guard.RunAsync(writing, () =>
            {
                block.Release();
                io.Parts.Discard(part);
            }).ConfigureAwait(false);
        }
        catch (AbandonedException)
        {
            throw;
        }
        catch
        {
            block.Release();
            throw;
        }
        io.Meter.Wrote(spec.Target, spec.Id, block.Length, block.Offset + block.Length);
        block.Release();
    }

    private async Task WriteIntoAsync(TargetId target, Microsoft.Win32.SafeHandles.SafeFileHandle output, Block block, CancellationToken token)
    {
        await io.BeforeWriteAsync(target, block.Length).ConfigureAwait(false);
        await RandomAccess.WriteAsync(output, block.Data, block.Offset, token).ConfigureAwait(false);
    }
}
