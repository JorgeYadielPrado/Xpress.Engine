using Microsoft.Win32.SafeHandles;
using System.Buffers;
using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Connection;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// Un destino copia él solo un fichero entero (<see cref="WriteFile"/>): los pequeños con copia directa
/// y todo lo de un destino aislado. Los pequeños (<see cref="WriteRules"/>) los copia el sistema y no se
/// aseguran en el disco uno a uno; los grandes van por trozos, leyendo el siguiente mientras se escribe
/// el anterior, y se aseguran antes de renombrar.
/// </summary>
internal sealed class PipelineWorker(PipelineContext io, AttemptErrors errors)
{
    private const int BufferSize = 4 * 1024 * 1024;

    public void Register(Routes routes) => routes.Effect<WriteFile>(write =>
    {
        var token = io.Tokens.Open(write.Id, write.Target);
        io.Chains.Then(write.Target, () => WriteAsync(write, token));
    });

    private async Task WriteAsync(WriteFile write, CancellationToken token)
    {
        string? part = null;
        try
        {
            token.ThrowIfCancellationRequested();
            var guard = io.Guard;
            var (expected, stamp) = await guard.RunAsync(() =>
            {
                // El motor nunca crea la raíz de un destino: si no está, el dispositivo no está.
                if (!io.Devices.RootExists(write.Root)) throw new ReasonException(ReasonCode.TargetDisconnected);
                var source = new FileInfo(write.Source);
                io.Folders.Enter(write.Destination);
                return (source.Length, source.LastWriteTimeUtc);
            }).ConfigureAwait(false);
            part = PartFiles.For(write.Destination);
            var thisPart = part;

            // Un parcial abandonado lo quita su propia operación cuando por fin vuelva.
            if (WriteRules.StyleOf(expected) == WriteStyle.Direct)
            {
                await guard.RunAsync(CopyDirectAsync(write, part, expected), () => io.Parts.Discard(thisPart)).ConfigureAwait(false);
                io.Meter.Wrote(write.Target, write.Id, (int)expected, expected);   // uno pequeño: de una vez
            }
            else await CopyStreamedAsync(write, part, expected, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            await guard.RunAsync(() =>
            {
                if (new FileInfo(write.Source) is var now && (now.Length != expected || now.LastWriteTimeUtc != stamp))
                    throw new ReasonException(ReasonCode.SourceChanged);
                PartFiles.Seal(thisPart, write.Destination, expected, stamp);
            }, () => io.Parts.Discard(thisPart)).ConfigureAwait(false);
            io.Tokens.Close(write.Id);
            io.Inbox.Post(new WriteFinished(write.Id, expected));
        }
        catch (Exception e) when (AttemptErrors.IsExpected(e))
        {
            // El parcial se quita antes de contestar: «cancelado» nunca deja nada a medias. Si el
            // dispositivo se fue con él, se quita cuando vuelva.
            if (io.Parts.Discard(part)) io.Inbox.Post(new PartLeft(write.Target, part!));
            io.Tokens.Close(write.Id);
            io.Inbox.Post(errors.Of(write.Id, e, io.Closing));
        }
    }

    /// <summary>Un pequeño: lo copia el sistema entero, de una vez (el freno lo ve como una lectura y una escritura).</summary>
    private async Task CopyDirectAsync(WriteFile write, string part, long length)
    {
        var size = (int)Math.Min(length, int.MaxValue);
        await io.BeforeReadAsync(write.Source, size).ConfigureAwait(false);
        await io.BeforeWriteAsync(write.Target, size).ConfigureAwait(false);
        await Task.Run(() => File.Copy(write.Source, part, overwrite: false)).ConfigureAwait(false);
    }

    /// <summary>
    /// Un grande: lee el trozo siguiente mientras escribe el anterior, y lo asegura en el disco. Cada
    /// operación tiene su plazo; un búfer que usa una operación abandonada no vuelve al pool hasta que ella vuelva.
    /// </summary>
    private async Task CopyStreamedAsync(WriteFile write, string part, long expected, CancellationToken token)
    {
        var guard = io.Guard;
        using var input = await guard.RunAsync(
            () => File.OpenHandle(write.Source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan),
            handle => handle.Dispose()).ConfigureAwait(false);
        using var output = await guard.RunAsync(() => PartFiles.Create(part), handle =>
        {
            handle.Dispose();
            io.Parts.Discard(part);
        }).ConfigureAwait(false);
        var current = ArrayPool<byte>.Shared.Rent(BufferSize);
        var next = ArrayPool<byte>.Shared.Rent(BufferSize);
        var lent = false;   // un búfer quedó en manos de una operación abandonada: no vuelve al pool
        try
        {
            var order = new SequentialWrite(expected);
            long offset = 0, unflushed = 0;
            var read = await ReadGuardedAsync(input, write.Source, current, 0, () => lent = true).ConfigureAwait(false);
            while (read > 0)
            {
                order.Next(offset, read);
                var block = current;
                var writing = WriteChunkAsync(write.Target, output, block, read, offset, token);
                int nextRead;
                try
                {
                    nextRead = await ReadGuardedAsync(input, write.Source, next, offset + read, () => lent = true).ConfigureAwait(false);
                }
                catch
                {
                    // La escritura en vuelo sigue usando su búfer: no vuelve al pool, y se vigila hasta que acabe.
                    lent = true;
                    guard.Forget(writing);
                    throw;
                }
                try
                {
                    await guard.RunAsync(writing).ConfigureAwait(false);
                }
                catch (AbandonedException)
                {
                    lent = true;
                    throw;
                }
                offset += read;
                unflushed += read;
                io.Meter.Wrote(write.Target, write.Id, read, offset);
                if (unflushed >= io.Parts.FlushEvery)
                {
                    unflushed = 0;
                    await io.FlushAsync(write.Target, output).ConfigureAwait(false);
                }
                (current, next) = (next, current);
                read = nextRead;
            }
            order.Complete();
            await io.FlushAsync(write.Target, output).ConfigureAwait(false);
        }
        finally
        {
            if (!lent)
            {
                ArrayPool<byte>.Shared.Return(current);
                ArrayPool<byte>.Shared.Return(next);
            }
        }
    }

    private async Task<int> ReadGuardedAsync(SafeFileHandle input, string source, byte[] buffer, long offset, Action lent)
    {
        try
        {
            return await io.Guard.RunAsync(ReadChunkAsync(input, source, buffer, offset)).ConfigureAwait(false);
        }
        catch (AbandonedException)
        {
            lent();
            throw;
        }
    }

    private async Task<int> ReadChunkAsync(SafeFileHandle input, string source, byte[] buffer, long offset)
    {
        await io.BeforeReadAsync(source, BufferSize).ConfigureAwait(false);
        return await RandomAccess.ReadAsync(input, buffer.AsMemory(0, BufferSize), offset, io.Closing).ConfigureAwait(false);
    }

    private async Task WriteChunkAsync(TargetId target, SafeFileHandle output, byte[] buffer, int length, long offset, CancellationToken token)
    {
        using var asks = io.Meter.Asks(target);
        await io.BeforeWriteAsync(target, length).ConfigureAwait(false);
        await RandomAccess.WriteAsync(output, buffer.AsMemory(0, length), offset, token).ConfigureAwait(false);
    }
}
