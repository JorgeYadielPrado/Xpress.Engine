using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// Un destino compartido copia él solo uno pequeño (<see cref="WriteFile"/>): de una vez, sin trozos ni RAM del motor. De
/// escribir se encarga <see cref="FileWriting"/>.
/// </summary>
internal sealed class SmallFileWorker(PipelineContext io)
{
    public void Register(Routes routes) => routes.Effect<WriteFile>(write =>
    {
        var token = io.Tokens.Open(write.Id, write.Target);
        io.Chains.Then(write.Target, () => CopyAsync(write, token));
    });

    private async Task CopyAsync(WriteFile write, CancellationToken token)
    {
        var to = new FileAddress(write.Id, write.Target, write.Root, write.Destination);
        FileWriting? writing = null;
        try
        {
            token.ThrowIfCancellationRequested();
            var source = await io.Guard.RunAsync(() => Look(write.Source)).ConfigureAwait(false);
            if (source.Length != write.Length) io.Inbox.Post(new SourceIsNow(write.Id, source.Length));
            writing = new FileWriting(io, to, source.Length);
            await writing.CopyWholeAsync(write.Source, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            await writing.SealAsync(source.LastWriteUtc, () =>
            {
                if (Look(write.Source) != source) throw new ReasonException(ReasonCode.SourceChanged);
            }).ConfigureAwait(false);
        }
        catch (Exception e) when (AttemptErrors.IsExpected(e))
        {
            await FileWriting.FailedAsync(io, to, writing, write.Source, e).ConfigureAwait(false);
        }
    }

    private Stamp Look(string source) => io.Devices.At(source).Files.Look(source) is { } seen
        ? new Stamp(seen.Length, seen.LastWriteUtc ?? default) : throw new FileNotFoundException(null, source);
}
