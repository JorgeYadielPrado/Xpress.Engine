using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Pipeline;

/// <summary>
/// Un destino compartido copia él solo uno pequeño (<see cref="WriteFile"/>): de una vez, sin trozos ni RAM del motor. De
/// escribir se encarga <see cref="FileWriting"/>.
/// </summary>
internal sealed class SmallFileWorker(PipelineContext io)
{
    public void Register(Routes routes) => routes.Effect<WriteFile>(write =>
    {
        var token = io.Tokens.Open(write.Id, write.Target);
        // Entero o nada: es un momento, y no se para a mitad.
        var hold = io.Chains.Of(write.Target).Hold;
        io.Chains.Then(write.Target, () => CopyAsync(write, hold, token));
    });

    private async Task CopyAsync(WriteFile write, TargetHold hold, CancellationToken token)
    {
        var to = new FileAddress(write.Id, write.Target, write.Root, write.Destination);
        FileWriting? writing = null;
        try
        {
            token.ThrowIfCancellationRequested();
            var source = await io.Guard.RunAsync(() => Look(write.Source)).ConfigureAwait(false);
            if (source.Length != write.Length)
            {
                io.Inbox.Post(new SourceIsNow(write.Id, source.Length));
            }

            writing = new FileWriting(io, to, source.Length);
            await hold.RunAsync(async () =>
            {
                await writing.CopyWholeAsync(write.Source, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                await writing.SealAsync(source.LastWriteUtc, () =>
                {
                    if (Look(write.Source) != source)
                    {
                        throw new ReasonException(ReasonCode.SourceChanged);
                    }
                }).ConfigureAwait(false);
            }, token).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            io.Note(e);
            await FileWriting.FailedAsync(io, to, writing, write.Source, await WhoAsync(e, write.Source).ConfigureAwait(false)).ConfigureAwait(false);
        }
    }

    /// <summary>Leer y escribir van juntos: si no contestó, se mira cuál de los dos fue. Sin eso, un origen colgado parecería el destino.</summary>
    private async Task<Exception> WhoAsync(Exception e, string source)
    {
        if (e is not AbandonedException hung || io.Closing.IsCancellationRequested)
        {
            return e;
        }

        try
        {
            await io.Guard.RunAsync(() => Look(source)).ConfigureAwait(false);
            return e;
        }
        catch (AbandonedException)
        {
            return new SourceStalledException(hung.Detail);
        }
        catch (Exception)
        {
            return e;
        }
    }

    private Stamp Look(string source) => io.Devices.At(source).Files.Look(source) is { } seen
        ? new Stamp(seen.Length, seen.LastWriteUtc ?? default) : throw new FileNotFoundException(null, source);
}
