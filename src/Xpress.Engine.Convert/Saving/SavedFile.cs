using System.Text.Json;
using System.Text.Json.Serialization;

namespace Xpress.Engine.Convert.Saving;

/// <summary>Una lista en el disco. Se escribe por detrás: muchos cambios seguidos son una sola escritura, con lo último.</summary>
/// <param name="empty">Lo que hay si aún no se guardó nada, o si no se entiende.</param>
internal sealed class SavedFile<T>(string path, T empty)
    where T : class
{
    private static readonly JsonSerializerOptions _json = new() { Converters = { new JsonStringEnumConverter() } };

    private readonly Lock _sync = new();
    private T? _next;
    private Task _writing = Task.CompletedTask;

    public T Read()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), _json) ?? empty : empty;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return empty; }   // no se entiende: se empieza de nuevo
    }

    public void Save(T saved)
    {
        lock (_sync)
        {
            var isIdle = _next is null;
            _next = saved;
            if (isIdle)
            {
                _writing = _writing.ContinueWith(_ => WriteAsync(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
            }
        }
    }

    /// <summary>Espera a que lo último esté en el disco.</summary>
    public Task FlushAsync()
    {
        lock (_sync)
        {
            return _writing;
        }
    }

    private async Task WriteAsync()
    {
        while (true)
        {
            T now;
            lock (_sync)
            {
                now = _next!;
            }

            await TryWriteAsync(now).ConfigureAwait(false);
            lock (_sync)
            {
                if (_next != now)
                {
                    continue;
                }

                _next = null;
                return;
            }
        }
    }

    /// <summary>Entero o nada: un apagón deja el de antes.</summary>
    private async Task TryWriteAsync(T saved)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None);
            await using (file.ConfigureAwait(false))
            {
                await file.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(saved, _json)).ConfigureAwait(false);
                // Sin esto, un apagón puede dejar el nombre bueno con el contenido a medias.
                file.Flush(flushToDisk: true);
            }

            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // sin sitio para guardarla, se sigue trabajando; se vuelve a intentar al próximo cambio
    }
}
