using System.Text.Json;
using System.Text.Json.Serialization;

namespace Xpress.Engine.Convert.Jobs;

/// <summary>Lo que se guarda para la próxima vez.</summary>
internal sealed record SavedQueue(ConvertSettings Settings, IReadOnlyList<ConvertJob> Jobs)
{
    public static SavedQueue Empty { get; } = new(new ConvertSettings(), []);
}

/// <summary>La cola en el disco. Se escribe por detrás: muchos cambios seguidos son una sola escritura, con lo último.</summary>
internal sealed class JobStore(string folder)
{
    private static readonly JsonSerializerOptions _json = new() { Converters = { new JsonStringEnumConverter() } };

    private readonly string _path = Path.Combine(folder, "queue.json");
    private readonly Lock _sync = new();
    private SavedQueue? _next;
    private Task _writing = Task.CompletedTask;

    public SavedQueue Read()
    {
        try
        {
            return File.Exists(_path) ? JsonSerializer.Deserialize<SavedQueue>(File.ReadAllBytes(_path), _json) ?? SavedQueue.Empty : SavedQueue.Empty;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return SavedQueue.Empty; }   // no se entiende: se empieza de nuevo
    }

    public void Save(SavedQueue queue)
    {
        lock (_sync)
        {
            var isIdle = _next is null;
            _next = queue;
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
            SavedQueue now;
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
    private async Task TryWriteAsync(SavedQueue queue)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var temp = _path + ".tmp";
            var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None);
            await using (file.ConfigureAwait(false))
            {
                await file.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(queue, _json)).ConfigureAwait(false);
                // Sin esto, un apagón puede dejar el nombre bueno con el contenido a medias.
                file.Flush(flushToDisk: true);
            }

            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // sin sitio para guardarla, se sigue convirtiendo; se vuelve a intentar al próximo cambio
    }
}
