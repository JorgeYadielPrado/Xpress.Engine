using System.Text.Json;

namespace Xpress.Engine.Convert.Saving;

/// <summary>Una lista en el disco. Se escribe por detrás: muchos cambios seguidos son una sola escritura, con lo último.</summary>
/// <param name="empty">Lo que hay si aún no se guardó nada, o si no se entiende.</param>
/// <param name="mayWrite">Se pregunta antes de cada escritura; sin él, siempre se puede.</param>
internal sealed class SavedFile<T>(string path, T empty, Func<Task<bool>>? mayWrite = null)
    where T : class
{
    private static readonly TimeSpan _shortest = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan _longest = TimeSpan.FromMilliseconds(640);

    private readonly Lock _sync = new();
    private T? _next;
    private Task _writing = Task.CompletedTask;

    public T Read()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), SavedJson.Options) ?? empty : empty;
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
    public static async Task WriteAsync(string path, T saved)
    {
        var temp = path + ".tmp";
        var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None);
        await using (file.ConfigureAwait(false))
        {
            await file.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(saved, SavedJson.Options)).ConfigureAwait(false);
            // Sin esto, un apagón puede dejar el nombre bueno con el contenido a medias.
            file.Flush(flushToDisk: true);
        }

        // Windows no deja cambiarlo mientras alguien lo lee, aunque sea un instante: otro equipo que lo mira, o el antivirus.
        for (var wait = _shortest; ; wait *= 2)
        {
            try
            {
                File.Move(temp, path, overwrite: true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && wait <= _longest)
            {
                await Task.Delay(wait).ConfigureAwait(false);
            }
        }
    }

    private async Task TryWriteAsync(T saved)
    {
        try
        {
            if (mayWrite is null || await mayWrite().ConfigureAwait(false))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await WriteAsync(path, saved).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // sin sitio para guardarla, se sigue trabajando; se vuelve a intentar al próximo cambio
    }
}
