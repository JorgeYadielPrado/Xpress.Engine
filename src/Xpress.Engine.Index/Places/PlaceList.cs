using System.Text.Json;

namespace Xpress.Engine.Index.Places;

/// <summary>Un sitio, como se guarda.</summary>
/// <param name="Mark">El disco en el que se conoció.</param>
internal sealed record SavedPlace(Guid Id, string Path, VolumeMark? Mark);

/// <summary>Los sitios del índice, en un fichero, y dónde va lo leído de cada uno.</summary>
internal sealed class PlaceList(string folder)
{
    private readonly string _file = Path.Combine(folder, "places.json");

    public string NamesOf(Guid id) => Path.Combine(folder, $"{id:N}.names");

    /// <summary>Un fichero roto no impide arrancar.</summary>
    public IReadOnlyList<SavedPlace> Read()
    {
        try
        {
            return File.Exists(_file) ? JsonSerializer.Deserialize<List<SavedPlace>>(File.ReadAllBytes(_file)) ?? [] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    /// <summary>Entero o nada: un apagón deja el de antes.</summary>
    public void Write(IEnumerable<SavedPlace> places)
    {
        Directory.CreateDirectory(folder);
        var temp = _file + ".tmp";
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(places.ToList()));
        File.Move(temp, _file, overwrite: true);
    }

    public void Forget(Guid id)
    {
        try
        {
            File.Delete(NamesOf(id));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // se queda un fichero que nadie usa
    }
}
