using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Favorites;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Favorites;

/// <summary>Un favorito, como lo ve la app.</summary>
/// <param name="Paths">Lo que se copia; vacío si es un sitio al que copiar.</param>
/// <param name="Device">El id del dispositivo al que se copia.</param>
/// <param name="Folder">La carpeta de él; sin ella, el dispositivo entero.</param>
/// <param name="IsAvailable">Se puede usar ya: lo que se copia está, o el dispositivo está conectado.</param>
/// <param name="Missing">De lo que se copia, lo que ya no está.</param>
/// <param name="Target">El destino que es ahora el dispositivo, si lo es.</param>
internal sealed record FavoriteView(
    string Id, string Name, IReadOnlyList<string> Paths, string? Device, string? Folder, bool IsAvailable, IReadOnlyList<string> Missing, int? Target, DateTime? LastUsed);

/// <summary>Los enseña con cómo están ahora.</summary>
internal sealed class FavoriteViews(CopyEngine engine, SeenDevices devices)
{
    public async Task<List<FavoriteView>> OfAsync(IReadOnlyList<Favorite> favorites)
    {
        var targets = (await engine.SnapshotAsync()).Targets;
        return await Task.Run(() => favorites.Select(f => Of(f, targets)).ToList());   // mirar si están puede tardar: un disco dormido o de red
    }

    public async Task<FavoriteView> OfAsync(Favorite favorite) => (await OfAsync([favorite]))[0];

    private FavoriteView Of(Favorite f, IReadOnlyList<TargetSnapshot> targets)
    {
        var device = devices.Now.FirstOrDefault(d => d.Info.Id == f.Device);
        List<string> missing = [.. f.Paths.Where(p => !Path.Exists(p))];
        return new FavoriteView(f.Id, f.Name, f.Paths, f.Device, f.Folder, f.Device is null ? missing.Count == 0 : device is not null, missing, device?.TargetIn(targets)?.Id.Value, f.LastUsed);
    }
}
