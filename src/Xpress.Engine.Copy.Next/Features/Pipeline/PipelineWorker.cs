using Xpress.Engine.Copy.Next.Platforms;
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
internal sealed class PipelineWorker(PipelineContext io)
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
            // El motor nunca crea la raíz de un destino: si no está, el dispositivo no está.
            if (!Directory.Exists(write.Root)) throw new ReasonException(ReasonCode.TargetDisconnected);
            var source = new FileInfo(write.Source);
            var expected = source.Length;
            var stamp = source.LastWriteTimeUtc;
            Directory.CreateDirectory(Path.GetDirectoryName(write.Destination)!);
            part = PartFile.For(write.Destination);

            if (WriteRules.StyleOf(expected) == WriteStyle.Direct) await CopyDirectAsync(write, part, expected).ConfigureAwait(false);
            else await CopyStreamedAsync(write, part, expected, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (new FileInfo(write.Source) is var now && (now.Length != expected || now.LastWriteTimeUtc != stamp))
                throw new ReasonException(ReasonCode.SourceChanged);
            PartFile.Seal(part, write.Destination, expected, stamp);
            io.Tokens.Close(write.Id);
            io.Inbox.Post(new WriteFinished(write.Id, expected));
        }
        catch (Exception e) when (AttemptErrors.IsExpected(e))
        {
            // El parcial se quita antes de contestar: «cancelado» nunca deja nada a medias.
            PartFile.Discard(part);
            io.Tokens.Close(write.Id);
            io.Inbox.Post(AttemptErrors.Of(write.Id, e, io.Closing));
        }
    }

    /// <summary>Un pequeño: lo copia el sistema entero, de una vez (el freno lo ve como una lectura y una escritura).</summary>
    private async Task CopyDirectAsync(WriteFile write, string part, long length)
    {
        var size = (int)Math.Min(length, int.MaxValue);
        await io.BeforeReadAsync(write.Source, size).ConfigureAwait(false);
        await io.BeforeWriteAsync(write.Target, size).ConfigureAwait(false);
        File.Copy(write.Source, part, overwrite: false);
    }

    /// <summary>Un grande: lee el trozo siguiente mientras escribe el anterior, y lo asegura en el disco.</summary>
    private async Task CopyStreamedAsync(WriteFile write, string part, long expected, CancellationToken closing)
    {
        using var input = File.OpenHandle(write.Source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);
        using var output = PartFile.Create(part);
        var current = ArrayPool<byte>.Shared.Rent(BufferSize);
        var next = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            var order = new SequentialWrite(expected);
            long offset = 0, unflushed = 0;
            await io.BeforeReadAsync(write.Source, BufferSize).ConfigureAwait(false);
            var read = await RandomAccess.ReadAsync(input, current.AsMemory(0, BufferSize), 0, closing).ConfigureAwait(false);
            while (read > 0)
            {
                order.Next(offset, read);
                await io.BeforeWriteAsync(write.Target, read).ConfigureAwait(false);
                var writing = RandomAccess.WriteAsync(output, current.AsMemory(0, read), offset, closing);
                await io.BeforeReadAsync(write.Source, BufferSize).ConfigureAwait(false);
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
            order.Complete();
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

    /// <summary>
    /// El fallo de un intento. Cortado al cerrar el motor: cancelado con <see cref="ReasonCode.EngineClosed"/>.
    /// Cortado por otra cosa (pausa, cancelar): cancelado sin razón; quien lo cortó decide qué sigue.
    /// </summary>
    /// Un error definitivo (disco lleno, nombre no válido, ruta larga…) lo dice su código: no se reintenta.
    public static WriteFailed Of(TransferId id, Exception e, CancellationToken closing) => e switch
    {
        _ when closing.IsCancellationRequested => new WriteFailed(id, ReasonCode.EngineClosed, null, Cancelled: true),
        OperationCanceledException => new WriteFailed(id, ReasonCode.Other, null, Cancelled: true),
        ReasonException reason => new WriteFailed(id, reason.Code, reason.Detail, Cancelled: false),
        PathTooLongException => new WriteFailed(id, ReasonCode.PathTooLong, null, Cancelled: false, Permanent: true),
        IOException io when Platform.Current.PermanentError(io.HResult) is { } code => new WriteFailed(id, code, null, Cancelled: false, Permanent: true),
        _ => new WriteFailed(id, ReasonCode.Other, e.Message, Cancelled: false),
    };
}
