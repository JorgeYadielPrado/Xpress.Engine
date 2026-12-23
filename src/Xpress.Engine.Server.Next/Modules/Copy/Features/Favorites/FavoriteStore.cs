using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Favorites;

/// <summary>Un favorito: unas rutas que se copian a menudo, o un sitio al que se copia a menudo (un dispositivo y, si se eligió, una carpeta suya).</summary>
internal sealed record Favorite(string Id, string Name, IReadOnlyList<string> Paths, string? Device = null, string? Folder = null, DateTime? LastUsed = null);

/// <summary>Los favoritos, en el orden en que se enseñan.</summary>
internal sealed class FavoriteStore(CopyFolders folders, IOptions<JsonOptions> json, CopyErrors errors)
{
    private readonly JsonStore<List<Favorite>> _all = new(folders.Favorites, json.Value.SerializerOptions, saved => saved ?? []);

    public IReadOnlyList<Favorite> All => _all.Current;

    public Result<Favorite> Find(string id) => _all.Current.Find(f => f.Id == id) is { } favorite ? favorite : errors.FavoriteNotFound;

    /// <summary>El que ya estaba, si es el mismo.</summary>
    public async Task<Favorite> AddAsync(Favorite favorite)
    {
        var all = await _all.ChangeAsync(all => all.Exists(f => Same(f, favorite)) ? all : [.. all, favorite]);
        return all.Find(f => Same(f, favorite))!;
    }

    /// <param name="index">Su sitio nuevo; null, el que tiene.</param>
    public async Task<Result<Favorite>> ChangeAsync(string id, Func<Favorite, Favorite> change, int? index = null)
    {
        await _all.ChangeAsync(all =>
        {
            var at = all.FindIndex(f => f.Id == id);
            if (at < 0) return all;
            var changed = change(all[at]);
            List<Favorite> others = [.. all.Where(f => f.Id != id)];
            others.Insert(Math.Clamp(index ?? at, 0, others.Count), changed);
            return others;
        });
        return Find(id);
    }

    /// <summary>False: no estaba.</summary>
    public async Task<bool> RemoveAsync(string id)
    {
        var before = All.Count;
        return (await _all.ChangeAsync(all => all.Exists(f => f.Id == id) ? [.. all.Where(f => f.Id != id)] : all)).Count < before;
    }

    private static bool Same(Favorite a, Favorite b) =>
        a.Device == b.Device && string.Equals(a.Folder, b.Folder, StringComparison.OrdinalIgnoreCase) && a.Paths.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(b.Paths);
}
