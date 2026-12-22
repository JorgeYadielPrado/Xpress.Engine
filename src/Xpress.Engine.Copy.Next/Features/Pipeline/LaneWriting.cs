using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>Un destino escribe lo que le llega por su carril y, si llegó entero y bien, le da su nombre.</summary>
internal sealed class LaneWriting(PipelineContext io)
{
    /// <param name="planned">Lo que medía el origen al planificarlo.</param>
    /// <param name="wrote">Se escribieron tantos bytes más.</param>
    public async Task RunAsync(Lane lane, string source, long planned, Action<int>? wrote = null)
    {
        var (spec, token) = (lane.Spec, lane.Token);
        var to = new FileAddress(spec.Id, spec.Target, spec.Root, spec.Destination);
        FileWriting? writing = null;
        try
        {
            token.ThrowIfCancellationRequested();
            var length = await lane.Length.WaitAsync(token).ConfigureAwait(false);
            if (length != planned) io.Inbox.Post(new SourceIsNow(spec.Id, length));
            writing = new FileWriting(io, to, length);
            await writing.StartAsync(spec.Write).ConfigureAwait(false);
            await foreach (var block in lane.ReadAllAsync(token).ConfigureAwait(false))
            {
                var bytes = block.Length;
                try
                {
                    await lane.WaitWhileHeldAsync().ConfigureAwait(false);
                    await writing.WriteAsync(block.Data, block.Offset, token, late: block.Release).ConfigureAwait(false);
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
            await FileWriting.FailedAsync(io, to, writing, source, e).ConfigureAwait(false);
        }
    }
}
