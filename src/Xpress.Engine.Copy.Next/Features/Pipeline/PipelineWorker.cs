using System.Buffers;
using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// Un destino lee él solo su fichero (<see cref="WriteFile"/>): los pequeños de cada uno y todo lo de uno aislado. Los
/// pequeños los copia el aparato de una vez; los grandes van por trozos, leyendo el siguiente mientras se escribe el
/// anterior. De escribir se encarga <see cref="FileWriting"/>.
/// </summary>
internal sealed class PipelineWorker(PipelineContext io)
{
    private const int BufferSize = 4 * 1024 * 1024;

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
            writing = new FileWriting(io, to, source.Length);
            if (source.Length < write.SmallLimit) await writing.CopyWholeAsync(write.Source, token).ConfigureAwait(false);
            else await CopyByChunksAsync(write.Source, writing, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            await writing.SealAsync(source.LastWriteUtc, () =>
            {
                if (Look(write.Source) != source) throw new ReasonException(ReasonCode.SourceChanged);
            }).ConfigureAwait(false);
        }
        catch (Exception e) when (AttemptErrors.IsExpected(e))
        {
            FileWriting.Failed(io, to, writing, write.Source, e);
        }
    }

    private Stamp Look(string source) => io.Devices.At(source).Files.Look(source) is { } seen
        ? new Stamp(seen.Length, seen.LastWriteUtc ?? default) : throw new FileNotFoundException(null, source);

    /// <summary>Un búfer que usa una operación abandonada no vuelve al pool: aún lo usa.</summary>
    private async Task CopyByChunksAsync(string source, FileWriting writing, CancellationToken token)
    {
        using var input = await io.Guard.RunAsync(() => io.Devices.At(source).Reader.Open(source), late => late.Dispose()).ConfigureAwait(false);
        await writing.StartAsync().ConfigureAwait(false);
        var current = ArrayPool<byte>.Shared.Rent(BufferSize);
        var next = ArrayPool<byte>.Shared.Rent(BufferSize);
        var lent = false;
        try
        {
            long offset = 0;
            var read = await ReadAsync(current, 0).ConfigureAwait(false);
            while (read > 0)
            {
                var putting = writing.WriteAsync(current.AsMemory(0, read), offset, token);
                int nextRead;
                try
                {
                    nextRead = await ReadAsync(next, offset + read).ConfigureAwait(false);
                }
                catch
                {
                    // La escritura en vuelo sigue usando su búfer: se vigila hasta que acabe.
                    lent = true;
                    io.Guard.Forget(putting);
                    throw;
                }
                await putting.ConfigureAwait(false);
                await writing.SecureIfDueAsync().ConfigureAwait(false);
                offset += read;
                (current, next) = (next, current);
                read = nextRead;
            }
            await writing.FinishAsync().ConfigureAwait(false);
        }
        catch (AbandonedException)
        {
            lent = true;
            throw;
        }
        finally
        {
            if (!lent)
            {
                ArrayPool<byte>.Shared.Return(current);
                ArrayPool<byte>.Shared.Return(next);
            }
        }

        async Task<int> ReadAsync(byte[] into, long at)
        {
            return await io.Guard.RunAsync(ReadChunkAsync()).ConfigureAwait(false);

            async Task<int> ReadChunkAsync()
            {
                await io.BeforeReadAsync(source, BufferSize).ConfigureAwait(false);
                return await input.ReadAsync(into.AsMemory(0, BufferSize), at, io.Closing).ConfigureAwait(false);
            }
        }
    }
}
