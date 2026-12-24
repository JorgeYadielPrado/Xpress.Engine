using System.Text.Json;

namespace Xpress.Engine.Server.Shared;

/// <summary>Un dato en memoria que se guarda en un fichero al cambiarlo. Leerlo no espera a nadie; los cambios van de uno en uno.</summary>
/// <param name="start">Con lo guardado, o null si no hay o no se entiende: un fichero roto no impide arrancar.</param>
internal sealed class JsonStore<T>(string path, JsonSerializerOptions json, Func<T?, T> start) where T : class
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private volatile T _current = start(JsonFile.Read<T>(path, json));

    public T Current => _current;

    /// <summary>Cambia el dato entero por otro. Si el cambio lanza o no se puede guardar, sigue el de antes.</summary>
    public async Task<T> ChangeAsync(Func<T, T> change)
    {
        await _turn.WaitAsync();
        try
        {
            var changed = change(_current);
            if (ReferenceEquals(changed, _current))
            {
                return changed;
            }

            await JsonFile.WriteAsync(path, changed, json);
            return _current = changed;
        }
        finally { _turn.Release(); }
    }
}
