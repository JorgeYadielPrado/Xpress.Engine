using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xpress.Engine.Copy;

namespace Xpress.Engine.Platform;

/// <summary>Una tarea de copia recibida por el pipe.</summary>
/// <param name="Sources">Ficheros o carpetas a copiar (rutas completas).</param>
/// <param name="Target">Carpeta o dispositivo de destino; sin él, el cliente decide (p. ej. todos los activos).</param>
public sealed record PipeCopy(IReadOnlyList<string> Sources, string? Target)
{
    /// <summary>No copiar: guardar <see cref="Sources"/> como favorito del cliente (por ejemplo, desde el menú del explorador de ficheros).</summary>
    public bool Favorite { get; init; }
}

/// <summary>
/// Named pipe para que cualquier shell (Windows, macOS, Linux) mande una tarea de copia al engine.
/// Cada conexión manda una línea JSON y recibe otra:
/// <code>
/// → {"sources":["/ruta/Serie"],"target":"/Volumes/USB"}
/// ← {"ok":true,"jobId":3}      o      {"ok":false,"error":"..."}
/// </code>
/// Con <c>"favorite":true</c> no se copia: las rutas se guardan como favorito (<see cref="PipeCopy.Favorite"/>)
/// y la respuesta es <c>{"ok":true}</c>.
/// En Windows es <c>\\.\pipe\{nombre}</c>; en macOS y Linux, un socket de dominio Unix
/// (si el nombre es una ruta absoluta, esa ruta: <c>nc -U ruta</c>). Solo el usuario que corre el
/// engine puede conectarse. Lo activa el cliente con <see cref="Start"/>; por defecto no hay pipe.
/// Es integración con la shell, no copia: por eso vive aquí y no en el motor.
/// </summary>
public static class CopyPipe
{
    private const int MaxMessage = 4 * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed record Request(string[]? Sources, string? Target, bool? Favorite = null);
    private sealed record Reply(bool Ok, long? JobId = null, string? Error = null);

    /// <summary>
    /// Empieza a escuchar en el pipe <paramref name="name"/> hasta que se cancela <paramref name="ct"/>.
    /// </summary>
    /// <param name="engine">El engine que copia.</param>
    /// <param name="name">Nombre del pipe, o una ruta absoluta del socket en macOS y Linux.</param>
    /// <param name="resolve">A qué destinos va cada tarea (el engine no sabe de dispositivos). Vacío: se rechaza.</param>
    /// <param name="ct">Cierra el pipe.</param>
    /// <param name="options">Cómo se copia (estructura, etc.), como en <see cref="CopyEngine.Copy(IEnumerable{string}, IEnumerable{Target}, CopyOptions?)"/>.</param>
    /// <param name="started">Opcional: se llama con cada trabajo creado (para registrarlo o anotarlo).</param>
    /// <param name="favorite">
    /// Opcional: guarda como favorito una petición con <see cref="PipeCopy.Favorite"/>; devuelve null si
    /// se guardó o el texto del error. Sin él, esas peticiones se rechazan.
    /// </param>
    /// <returns>La escucha; termina al cancelar.</returns>
    public static Task Start(CopyEngine engine, string name, Func<PipeCopy, IReadOnlyList<Target>> resolve,
        CancellationToken ct, CopyOptions? options = null, Action<CopyJob, PipeCopy>? started = null,
        Func<PipeCopy, string?>? favorite = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (Path.IsPathRooted(name) && Path.GetDirectoryName(name) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
        return ListenAsync(engine, name, new Handlers(resolve, options, started, favorite), ct);
    }

    private sealed record Handlers(Func<PipeCopy, IReadOnlyList<Target>> Resolve, CopyOptions? Options,
        Action<CopyJob, PipeCopy>? Started, Func<PipeCopy, string?>? Favorite);

    private static async Task ListenAsync(CopyEngine engine, string name, Handlers handlers, CancellationToken ct)
    {
        // Escuchar nunca en el hilo de quien llama (puede ser el de una ventana).
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        // Cada conexión en su tarea, para que la escucha siga con la siguiente shell; al cerrar se esperan todas.
        var serving = new List<Task>();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                NamedPipeServerStream server;
                try
                {
                    server = new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { return; }
                catch (IOException)
                {
                    // Nombre ocupado un instante (otra instancia cerrándose): se reintenta.
                    try { await Task.Delay(200, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
                    continue;
                }
                serving.RemoveAll(t => t.IsCompleted);
                serving.Add(ServeAsync(server, engine, handlers, ct));
            }
        }
        finally
        {
            await Task.WhenAll(serving).ConfigureAwait(false);
        }
    }

    private static async Task ServeAsync(NamedPipeServerStream pipe, CopyEngine engine, Handlers handlers, CancellationToken ct)
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        await using var _ = pipe;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var line = await ReadLineAsync(pipe, timeout.Token).ConfigureAwait(false);
            var reply = Handle(line, engine, handlers);
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(reply, Json) + "\n");
            await pipe.WriteAsync(bytes, timeout.Token).ConfigureAwait(false);
            await pipe.FlushAsync(timeout.Token).ConfigureAwait(false);
            if (OperatingSystem.IsWindows()) pipe.WaitForPipeDrain();
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // La shell se fue antes de tiempo o se cierra el engine: nada que responder.
        }
    }

    private static Reply Handle(string? line, CopyEngine engine, Handlers handlers)
    {
        // null en el engine es inglés (la cultura neutra de los recursos), no la del hilo.
        var culture = engine.Culture ?? System.Globalization.CultureInfo.InvariantCulture;
        if (line is null) return new Reply(false, Error: PlatformTexts.Get("PipeEmpty", culture));
        Request? request;
        try { request = JsonSerializer.Deserialize<Request>(line, Json); }
        catch (JsonException) { return new Reply(false, Error: PlatformTexts.Get("PipeInvalidJson", culture)); }
        var sources = request?.Sources?.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToArray() ?? [];
        if (sources.Length == 0) return new Reply(false, Error: PlatformTexts.Get("PipeNoSources", culture));
        var missing = sources.FirstOrDefault(s => !File.Exists(s) && !Directory.Exists(s));
        if (missing is not null) return new Reply(false, Error: PlatformTexts.Format("PipeSourceNotFound", culture, missing));

        var copy = new PipeCopy(sources, string.IsNullOrWhiteSpace(request!.Target) ? null : request.Target.Trim())
        {
            Favorite = request.Favorite == true,
        };
        if (copy.Favorite)
        {
            if (handlers.Favorite is null) return new Reply(false, Error: PlatformTexts.Get("PipeNoFavorites", culture));
            string? failed;
            try { failed = handlers.Favorite(copy); }
            catch (Exception e) { return new Reply(false, Error: e.Message); }
            return failed is null ? new Reply(true) : new Reply(false, Error: failed);
        }
        IReadOnlyList<Target> targets;
        try { targets = handlers.Resolve(copy); }
        catch (Exception e) { return new Reply(false, Error: e.Message); }
        if (targets.Count == 0) return new Reply(false, Error: copy.Target is null ? PlatformTexts.Get("PipeNoTargets", culture) : PlatformTexts.Format("PipeNoDevice", culture, copy.Target));

        try
        {
            var job = engine.Copy(sources, targets, handlers.Options);
            handlers.Started?.Invoke(job, copy);
            return new Reply(true, job.Id);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException)
        {
            return new Reply(false, Error: e.Message);
        }
    }

    /// <summary>Lee hasta el primer salto de línea (o el final). Null si está vacío o pasa de 4 MB.</summary>
    private static async Task<string?> ReadLineAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (read == 0) break;
            var end = Array.IndexOf(chunk, (byte)'\n', 0, read);
            buffer.Write(chunk, 0, end >= 0 ? end : read);
            if (buffer.Length > MaxMessage) return null;
            if (end >= 0) break;
        }
        var text = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length).Trim();
        return text.Length == 0 ? null : text;
    }

    /// <summary>Manda una tarea de copia (o un favorito, con <see cref="PipeCopy.Favorite"/>) a un engine que escucha en <paramref name="name"/> y devuelve su respuesta (una línea JSON).</summary>
    public static async Task<string> SendAsync(string name, PipeCopy copy, CancellationToken ct = default)
    {
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await client.ConnectAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
        var line = JsonSerializer.Serialize(new Request([.. copy.Sources], copy.Target, copy.Favorite ? true : null), Json) + "\n";
        await client.WriteAsync(Encoding.UTF8.GetBytes(line), ct).ConfigureAwait(false);
        await client.FlushAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(client, Encoding.UTF8);
        return await reader.ReadLineAsync(ct).ConfigureAwait(false) ?? "";
    }
}
