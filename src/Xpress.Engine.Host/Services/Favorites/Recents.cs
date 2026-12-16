using System.Text.Json;
using System.Text.Json.Serialization;

namespace Xpress.Engine.Host.Services;

/// <summary>Un destino de una tirada reciente: su dispositivo (si se sabe) y el nombre con el que se vio.</summary>
internal sealed record RecentTarget(string? DeviceId, string Name);

/// <summary>
/// Una tirada tal como se pidió: qué rutas, a qué dispositivos y cómo. Se guarda al pedirla (desde la
/// ventana, un favorito o la shell), así se puede repetir o guardar como favorito.
/// </summary>
internal sealed record RecentData(
    string Id, DateTime AtUtc, string[] Paths, RecentTarget[] Targets, string Mode,
    bool OnlyFiles, string? Folder, bool Explorer, bool Moved);

/// <summary>
/// Las últimas tiradas, en <c>recientes.json</c> de la carpeta de datos, la más nueva primero. Lo
/// mismo tirado otra vez (las mismas rutas) sube arriba en vez de repetirse. Se guardan las
/// <see cref="Max"/> últimas.
/// </summary>
internal sealed class Recents(string dataDir)
{
    public const int Max = 50;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly Lock _sync = new();
    private List<RecentData>? _items;

    public string FilePath { get; } = Path.Combine(dataDir, "recientes.json");   // nombre ya en disco: no es un texto

    public IReadOnlyList<RecentData> List(int limit)
    {
        lock (_sync) return [.. Items().Take(Math.Clamp(limit, 1, Max))];
    }

    public RecentData? Find(string id)
    {
        lock (_sync) return Items().FirstOrDefault(r => r.Id == id);
    }

    public void Add(RecentData recent)
    {
        lock (_sync)
        {
            var items = Items();
            items.RemoveAll(r => Same(r, recent));
            items.Insert(0, recent);
            if (items.Count > Max) items.RemoveRange(Max, items.Count - Max);
            Save();
        }
    }

    public bool Delete(string id)
    {
        lock (_sync)
        {
            if (Items().RemoveAll(r => r.Id == id) == 0) return false;
            Save();
            return true;
        }
    }

    /// <summary>
    /// Lo mismo tirado otra vez, a donde sea y como sea: las mismas rutas (en cualquier orden). Sale
    /// una sola vez, arriba, con los destinos y el modo de la última.
    /// </summary>
    private static bool Same(RecentData a, RecentData b) =>
        a.Paths.Length == b.Paths.Length && a.Paths.ToHashSet(PathComparer).SetEquals(b.Paths);

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private List<RecentData> Items()
    {
        if (_items is not null) return _items;
        try
        {
            _items = File.Exists(FilePath)
                ? JsonSerializer.Deserialize<List<RecentData>>(File.ReadAllText(FilePath), Json)?
                    .Where(r => r is { Id: not null, Mode: not null })
                    .Select(r => r with { Paths = r.Paths ?? [], Targets = r.Targets ?? [] })
                    .Aggregate(new List<RecentData>(), (kept, r) => { if (!kept.Any(k => Same(k, r))) kept.Add(r); return kept; })
                    ?? []
                : [];
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            _items = [];   // un fichero roto no impide arrancar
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
