using System.IO.Pipes;
using System.Text;

namespace Xpress.Engine.Server.Modules.Copy.Features.Shell;

/// <summary>
/// Un pipe para que cualquier shell pida una copia (<c>docs/pipe.md</c>): cada conexión manda una línea JSON y recibe otra. Solo puede
/// conectarse el usuario que corre el servidor.
/// </summary>
internal sealed class ShellPipe(CopyModuleOptions options, ShellRequests requests, ILogger<ShellPipe> log) : BackgroundService
{
    private const int _mostBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _busyName = TimeSpan.FromMilliseconds(200);

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        if (options.Pipe is not { } name)
        {
            return;
        }

        List<Task> serving = [];
        NamedPipeServerStream? next = null;
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                var pipe = next ?? Open(name);
                next = null;
                try
                {
                    await pipe.WaitForConnectionAsync(stopping);
                }
                catch
                {
                    await pipe.DisposeAsync();
                    throw;
                }
                serving.RemoveAll(s => s.IsCompleted);
                try
                { next = Open(name); }   // antes de atender a esta: siempre hay alguien escuchando, y la que llega ahora no se pierde
                finally { serving.Add(ServeAsync(pipe, stopping)); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                log.LogDebug(e, "Pipe");   // el nombre lo tiene otra copia que se está cerrando: se prueba otra vez
                await Task.Delay(_busyName, stopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            catch (OperationCanceledException) { break; }
        }
        if (next is not null)
        {
            await next.DisposeAsync();
        }

        await Task.WhenAll(serving);
    }

    private static NamedPipeServerStream Open(string name)
    {
        if (Path.IsPathRooted(name))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(name)!);
        }

        return new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken stopping)
    {
        await using var _ = pipe;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        limit.CancelAfter(_patience);
        try
        {
            var answer = await requests.AnswerAsync(await ReadLineAsync(pipe, limit.Token));
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(answer + "\n"), limit.Token);
            await pipe.FlushAsync(limit.Token);
            if (OperatingSystem.IsWindows())
            {
                pipe.WaitForPipeDrain();
            }
        }
        catch (Exception e) { log.LogDebug(e, "Pipe"); }   // la shell se fue, o se cierra: nadie espera la respuesta
    }

    /// <summary>Hasta el primer salto de línea o el final. Null si no hay nada o es demasiado.</summary>
    private static async Task<string?> ReadLineAsync(Stream stream, CancellationToken cancel)
    {
        using var line = new MemoryStream();
        var chunk = new byte[8192];
        while (await stream.ReadAsync(chunk, cancel) is > 0 and var read)
        {
            var end = Array.IndexOf(chunk, (byte)'\n', 0, read);
            line.Write(chunk, 0, end >= 0 ? end : read);
            if (line.Length > _mostBytes)
            {
                return null;
            }

            if (end >= 0)
            {
                break;
            }
        }
        return Encoding.UTF8.GetString(line.ToArray()).Trim() is { Length: > 0 } text ? text : null;
    }
}
