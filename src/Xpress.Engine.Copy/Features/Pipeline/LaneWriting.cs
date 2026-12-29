using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Pipeline;

/// <summary>Un destino escribe lo que le llega por su carril y, si llegó entero y bien, le da su nombre.</summary>
internal sealed class LaneWriting(PipelineContext io)
{
    /// <param name="planned">Lo que medía el origen al planificarlo.</param>
    /// <param name="wrote">Se escribieron tantos bytes más.</param>
    public async Task RunAsync(Lane lane, string source, long planned, Action<int>? wrote = null)
    {
        var (spec, token) = (lane.Spec, lane.Token);
        var to = new FileAddress(spec.Id, spec.Target, spec.Root, spec.Destination);
        var kept = io.Kept.Take(spec.Id);
        var writing = kept?.Writing;
        var began = kept?.Source ?? default;   // cómo era el origen al empezar lo escrito
        try
        {
            token.ThrowIfCancellationRequested();
            if (kept is not null && spec.From == 0)
            {
                await kept.Writing.QuitAsync().ConfigureAwait(false);   // se pidió desde el principio
                writing = null;
            }
            var now = await lane.Source.WaitAsync(token).ConfigureAwait(false);
            if (now.Length != planned)
            {
                io.Inbox.Post(new SourceIsNow(spec.Id, now.Length));
            }

            if (writing is null)
            {
                if (spec.From > 0)
                {
                    throw new ReasonException(ReasonCode.IncompleteWrite);   // su parcial ya no está
                }

                began = now;
                writing = new FileWriting(io, to, now.Length);
                await lane.WhenOpenAsync(() => writing.StartAsync(spec.Write, now.LastWriteUtc)).ConfigureAwait(false);
            }
            else if (now != began || writing.Written != spec.From)
            {
                throw new ReasonException(ReasonCode.SourceChanged);
            }

            await foreach (var block in lane.ReadAllAsync(token).ConfigureAwait(false))
            {
                var bytes = block.Length;
                try
                {
                    await lane.WhenOpenAsync(() => writing.WriteAsync(block.Data, block.Offset, token, late: block.Release)).ConfigureAwait(false);
                }
                catch (AbandonedException)
                {
                    lane.LeaveBehind(bytes);
                    throw;   // aún se está escribiendo: el trozo se suelta cuando vuelva
                }
                catch
                {
                    lane.Release(block);
                    throw;
                }
                lane.Release(block);
                wrote?.Invoke(bytes);
                await lane.WhenOpenAsync(writing.SecureIfDueAsync).ConfigureAwait(false);
            }
            await lane.WhenOpenAsync(writing.FinishAsync).ConfigureAwait(false);
            await lane.WhenOpenAsync(() => writing.SealAsync(lane.SourceStamp)).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            io.Note(e);
            // El carril se sigue vaciando aparte hasta que el lector lo cierre: este destino no espera a
            // que el lector acabe el fichero para los demás (una pausa vuelve a la cola al momento).
            io.Chains.Track(lane.AbandonAsync());
            if (e is OperationCanceledException && writing is { HasStarted: true } && io.Tokens.Keeps(spec.Id) && !io.Closing.IsCancellationRequested)
            {
                Keep(spec.Id, writing, began);   // sin volver a mirar el origen: puede no contestar, o ser ya otro
                return;
            }
            await FileWriting.FailedAsync(io, to, writing, source, e).ConfigureAwait(false);
        }
    }

    /// <summary>Su destino está parado y estorbaba: suelta lo leído, pero lo escrito se queda y seguirá desde ahí.</summary>
    private void Keep(TransferId id, FileWriting writing, Stamp source)
    {
        writing.Pause();
        io.Kept.Keep(id, new KeptPart(writing, source));
        io.Tokens.Close(id);
        io.Inbox.Post(new WritePaused(id, writing.Written));
    }
}
