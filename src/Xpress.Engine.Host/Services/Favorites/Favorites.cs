using System.Text.Json;
using System.Text.Json.Serialization;

namespace Xpress.Engine.Host.Services;

/// <summary>
/// Un favorito guardado. De origen (<c>source</c>): unas carpetas o ficheros que se copian a menudo,
/// la «matriz»; se copian a los discos que se elijan y cada uno recibe solo lo que le falta o cambió
/// (copiar nunca borra). De destino (<c>target</c>): un dispositivo, por su identificador estable, y
/// opcionalmente una carpeta suya.
/// </summary>
internal sealed record FavoriteData(
    string Id, string Name, string Kind, string[] Paths, string? DeviceId, string? Folder,
    DateTime CreatedUtc, DateTime? LastUsedUtc);

/// <summary>
/// Los favoritos, en <c>favoritos.json</c> de la carpeta de datos, en el orden en que se enseñan.
/// Se escribe entero en un temporal y se renombra: un corte nunca deja el fichero a medias.
/// </summary>
internal sealed class Favorites(string dataDir)
{
    public const string SourceKind = "source";
    public const string TargetKind = "target";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly Lock _sync = new();
    private List<FavoriteData>? _items;

    public string FilePath { get; } = Path.Combine(dataDir, "favoritos.json");   // nombre ya en disco: no es un texto

    public IReadOnlyList<FavoriteData> List()
    {
        lock (_sync) return [.. Items()];
    }

    public FavoriteData? Find(string id)
    {
        lock (_sync) return Items().FirstOrDefault(f => f.Id == id);
    }

    public FavoriteData Add(FavoriteData favorite)
    {
        lock (_sync)
        {
            // Lo mismo dos veces no: se devuelve el que ya estaba.
            var same = Items().FirstOrDefault(f => f.Kind == favorite.Kind && SameAs(f, favorite));
            if (same is not null) return same;
            Items().Add(favorite);
            Save();
            return favorite;
        }
    }

    /// <summary>Cambia nombre o posición. Null si no existe.</summary>
    public FavoriteData? Update(string id, string? name, int? index)
    {
        lock (_sync)
        {
            var items = Items();
            var at = items.FindIndex(f => f.Id == id);
            if (at < 0) return null;
            var item = items[at];
            if (!string.IsNullOrWhiteSpace(name)) item = item with { Name = name.Trim() };
            items.RemoveAt(at);
            items.Insert(index is { } i ? Math.Clamp(i, 0, items.Count) : at, item);
            Save();
            return item;
        }
    }

    public bool Delete(string id)
    {
        lock (_sync)
        {
            if (Items().RemoveAll(f => f.Id == id) == 0) return false;
            Save();
            return true;
        }
    }

    public void Touch(string id)
    {
        lock (_sync)
        {
            var items = Items();
            var at = items.FindIndex(f => f.Id == id);
            if (at < 0) return;
            items[at] = items[at] with { LastUsedUtc = DateTime.UtcNow };
            Save();
        }
    }

    private static bool SameAs(FavoriteData a, FavoriteData b) => a.Kind == Favorites.SourceKind
        ? a.Paths.Order(StringComparer.Ordinal).SequenceEqual(b.Paths.Order(StringComparer.Ordinal), PathComparer)
        : a.DeviceId == b.DeviceId && PathComparer.Equals(a.Folder ?? "", b.Folder ?? "");

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private List<FavoriteData> Items()
    {
        if (_items is not null) return _items;
        try
        {
            _items = File.Exists(FilePath)
                ? JsonSerializer.Deserialize<List<FavoriteData>>(File.ReadAllText(FilePath), Json)?
                    .Where(f => f is { Id: not null, Name: not null, Kind: SourceKind or TargetKind })
                    .Select(f => f with { Paths = f.Paths ?? [] })
                    .ToList() ?? []
                : [];
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            _items = [];   // un fichero roto no impide arrancar; se reescribe al guardar el siguiente
        }
        return _items;
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_items, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Sin poder guardar, siguen valiendo mientras la app esté abierta.
        }
    }
}
