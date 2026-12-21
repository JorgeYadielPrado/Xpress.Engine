using System.Buffers;
using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// Un destino copia él solo un fichero entero (<see cref="WriteFile"/>): los pequeños con copia directa
/// y todo lo de un destino aislado. Los pequeños (<see cref="WriteRules"/>) los copia el sistema y no se
/// aseguran en el disco uno a uno; los grandes van por trozos, leyendo el siguiente mientras se escribe
/// el anterior, y se aseguran antes de renombrar.
/// </summary>
internal sealed class PipelineWorker(IInbox inbox, TargetChains chains, CancellationToken closing)
{
    private const int BufferSize = 4 * 1024 * 1024;

    public void Register(Routes routes) => routes.Effect<WriteFile>(write => chains.Then(write.Target, () => WriteAsync(write)));

    private async Task WriteAsync(WriteFile write)
    {
        string? part = null;
        try
        {
            closing.ThrowIfCancellationRequested();
            // El motor nunca crea la raíz de un destino: si no está, el dispositivo no está.
            if (!Directory.Exists(write.Root)) throw new ReasonException(ReasonCode.TargetDisconnected);
            var source = new FileInfo(write.Source);
            var expected = source.Length;
            var stamp = source.LastWriteTimeUtc;
            Directory.CreateDirectory(Path.GetDirectoryName(write.Destination)!);
            part = PartFile.For(write.Destination);

            if (WriteRules.StyleOf(expected) == WriteStyle.Direct) File.Copy(write.Source, part, overwrite: false);
            else await CopyStreamedAsync(write.Source, part).ConfigureAwait(false);
            closing.ThrowIfCancellationRequested();
            if (new FileInfo(write.Source) is var now && (now.Length != expected || now.LastWriteTimeUtc != stamp))
                throw new ReasonException(ReasonCode.SourceChanged);
            PartFile.Seal(part, write.Destination, expected, stamp);
            inbox.Post(new WriteFinished(write.Id, expected));
        }
        catch (Exception e) when (AttemptErrors.IsExpected(e))
        {
            PartFile.Discard(part);
            inbox.Post(AttemptErrors.Of(write.Id, e, closing));
        }
    }

    /// <summary>Un grande: lee el trozo siguiente mientras escribe el anterior, y lo asegura en el disco.</summary>
    private async Task CopyStreamedAsync(string source, string part)
    {
        using var input = File.OpenHandle(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);
        using var output = PartFile.Create(part);
        var current = ArrayPool<byte>.Shared.Rent(BufferSize);
        var next = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            long offset = 0, unflushed = 0;
            var read = await RandomAccess.ReadAsync(input, current.AsMemory(0, BufferSize), 0, closing).ConfigureAwait(false);
            while (read > 0)
            {
                var writing = RandomAccess.WriteAsync(output, current.AsMemory(0, read), offset, closing);
                var nextRead = await RandomAccess.ReadAsync(input, next.AsMemory(0, BufferSize), offset + read, closing).ConfigureAwait(false);
                await writing.ConfigureAwait(false);
                offset += read;
                unflushed += read;
                if (unflushed >= PartFile.FlushEvery)
                {
                    unflushed = 0;
                    PartFile.Flush(output);
                }
                (current, next) = (next, current);
                read = nextRead;
            }
            PartFile.Flush(output);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(current);
            ArrayPool<byte>.Shared.Return(next);
        }
    }
}

/// <summary>Cómo se cuenta un fallo de E/S de un intento.</summary>
internal static class AttemptErrors
{
    /// <summary>Lo que un intento puede encontrarse; lo demás es un error del motor y no se traga.</summary>
    public static bool IsExpected(Exception e) =>
        e is OperationCanceledException or IOException or UnauthorizedAccessException or NotSupportedException;

    public static WriteFailed Of(TransferId id, Exception e, CancellationToken closing) => e switch
    {
        OperationCanceledException => new WriteFailed(id, ReasonCode.EngineClosed, null, Cancelled: true),
        _ when closing.IsCancellationRequested => new WriteFailed(id, ReasonCode.EngineClosed, null, Cancelled: true),
        ReasonException reason => new WriteFailed(id, reason.Code, reason.Detail, Cancelled: false),
        _ => new WriteFailed(id, ReasonCode.Other, e.Message, Cancelled: false),
    };
}
