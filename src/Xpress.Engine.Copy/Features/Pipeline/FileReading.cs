using Xpress.Engine.Copy.Features.Dispatch;

namespace Xpress.Engine.Copy.Features.Pipeline;

/// <summary>Un fichero que leer y a quién darle sus trozos.</summary>
/// <param name="Length">Lo que medía al planificarlo: se copia como esté ahora.</param>
/// <param name="KeepFreeRam">RAM del sistema que no se ocupa: con menos libre, el lector espera a sus carriles.</param>
/// <param name="From">Desde qué byte.</param>
/// <param name="Original">Lo lee un disco que ayuda: la fecha del original (<see cref="ReadShared.Original"/>).</param>
internal sealed record ReadOrder(string Source, long Length, IReadOnlyList<Lane> Lanes, BlockPool Pool, ReadBudget Budget, long KeepFreeRam = 0, DateTime? Original = null, long From = 0, IReadWatch? Watch = null);

/// <summary>
/// Leer un fichero una sola vez y dar cada trozo, por referencia, a sus carriles: los de una lectura compartida o el único
/// de un destino aislado. Cuánta RAM usa ya viene decidido: solo gasta la suya y solo espera a sus carriles.
/// </summary>
internal sealed class FileReading(PipelineContext io)
{
    /// <summary>Contesta si se leyó bien. Pase lo que pase, cierra los carriles.</summary>
    public async Task<bool> RunAsync(ReadOrder order)
    {
        await Task.Yield();   // fuera del hilo del coordinador
        Exception? failure = null;
        var stamp = default(Stamp);
        order.Pool.ReadStarted();
        try
        {
            stamp = await LookAsync(order.Source).ConfigureAwait(false);
            // El de un ayudante tiene que ser el mismo; el de siempre se copia como está ahora, aunque haya cambiado en la cola.
            if (order.Original is not null && stamp.Length != order.Length)
            {
                throw new ReasonException(ReasonCode.HelperMismatch);
            }

            foreach (var lane in order.Lanes)
            {
                lane.Opened(order.Original is { } original ? stamp with { LastWriteUtc = original } : stamp);
            }

            await ReadAsync(order, stamp.Length).ConfigureAwait(false);
            if (await LookAsync(order.Source).ConfigureAwait(false) != stamp)
            {
                throw new ReasonException(ReasonCode.SourceChanged);
            }
        }
        catch (Exception e)
        {
            io.Note(e);
            failure = io.Closing.IsCancellationRequested ? e
                : order.Original is not null ? new ReasonException(ReasonCode.HelperMismatch)
                : e is AbandonedException hung ? new SourceStalledException(hung.Detail) : e;
        }
        finally
        {
            foreach (var lane in order.Lanes)
            {
                lane.Close(order.Original ?? stamp.LastWriteUtc, failure);
            }

            order.Pool.ReadEnded();
        }
        return failure is null;
    }

    private Task<Stamp> LookAsync(string source) => io.Guard.RunAsync(() => io.Devices.At(source).Files.Look(source) is { } seen
        ? new Stamp(seen.Length, seen.LastWriteUtc ?? default) : throw new FileNotFoundException(null, source));

    private async Task ReadAsync(ReadOrder order, long length)
    {
        using var source = await io.Guard.RunAsync(() => io.Devices.At(order.Source).Reader.Open(order.Source), late => late.Dispose()).ConfigureAwait(false);
        for (var offset = order.From; offset < length;)
        {
            var size = (int)Math.Min(order.Pool.Chunk, length - offset);
            foreach (var lane in order.Lanes)
            {
                if (!lane.Alive)
                {
                    continue;
                }

                await WaitAsync(lane.WaitForRoomAsync(size, io.Closing), [lane], order.Watch).ConfigureAwait(false);
            }
            var live = order.Lanes.Where(l => l.Alive).ToList();
            if (live.Count == 0)
            {
                return;
            }

            await WaitAsync(new ValueTask(WaitForFreeRamAsync(order.Budget, order.KeepFreeRam)), live, order.Watch).ConfigureAwait(false);
            await WaitAsync(order.Budget.TakeAsync(io.Closing), live, order.Watch).ConfigureAwait(false);
            var block = Block.Rent(order.Pool, order.Budget);
            var got = await ReadBlockAsync(source, order.Source, block, offset, size).ConfigureAwait(false);
            block.SetReferences(live.Count);
            await PublishAsync(block, live, order.Watch).ConfigureAwait(false);
            offset += got;
            order.Watch?.Got(got);
        }
    }

    /// <summary>Espera a unos destinos. Si alguno está parado, avisa: no puede retener al lector, que es de todos.</summary>
    private async ValueTask WaitAsync(ValueTask room, IReadOnlyList<Lane> lanes, IReadWatch? watch)
    {
        if (room.IsCompleted)
        {
            await room.ConfigureAwait(false);
            return;
        }
        watch?.Waits(true);
        foreach (var lane in lanes)
        {
            if (lane.Await(true))
            {
                io.Inbox.Post(new InTheWay(lane.Spec.Target));
            }
        }

        try
        {
            await room.ConfigureAwait(false);
        }
        finally
        {
            foreach (var lane in lanes)
            {
                lane.Await(false);
            }

            watch?.Waits(false);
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
            if (budget.InUse == 0 || io.Memory.AvailableRam() is not long free || free >= keepFree)
            {
                return;
            }

            await next.WaitAsync(io.Closing).ConfigureAwait(false);
        }
    }

    private async Task<int> ReadBlockAsync(IOpenFile source, string path, Block block, long offset, int size)
    {
        try
        {
            // Si la lectura se abandona, el trozo lo suelta ella al volver, bien o con un error: aún escribe en él.
            var reading = ReadIntoAsync(source, path, block, offset, size);
            await io.Guard.RunAsync((Task)reading, () => Drop(block), size).ConfigureAwait(false);
            var got = await reading.ConfigureAwait(false);
            if (got < size)
            {
                throw new ReasonException(ReasonCode.SourceChanged);   // el origen encogió
            }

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
        // Hasta llenar el trozo: uno a medias dejaría los siguientes sin alinear, y sin caché no se podrían escribir.
        var got = 0;
        while (got < size && await source.ReadAsync(block.Space[got..size], offset + got, io.Closing).ConfigureAwait(false) is > 0 and var more)
        {
            got += more;
        }

        return got;
    }

    private static void Drop(Block block)
    {
        block.SetReferences(1);
        block.Release();
    }

    /// <summary>Da el trozo a cada carril vivo; si se corta a mitad, suelta las referencias no entregadas.</summary>
    private async Task PublishAsync(Block block, List<Lane> live, IReadWatch? watch)
    {
        var given = 0;
        try
        {
            foreach (var lane in live)
            {
                await WaitAsync(lane.PublishAsync(block, io.Closing), [lane], watch).ConfigureAwait(false);
                given++;
            }
        }
        catch
        {
            for (var i = given; i < live.Count; i++)
            {
                block.Release();
            }

            throw;
        }
    }
}
