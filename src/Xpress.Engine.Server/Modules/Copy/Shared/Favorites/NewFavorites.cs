using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Favorites;

/// <summary>Un favorito nuevo, con el nombre que se le dio o el de lo que guarda.</summary>
internal sealed class NewFavorites(SeenDevices devices, CopyErrors errors, ServerTexts texts)
{
    public Result<Favorite> OfPaths(IReadOnlyList<string> paths, string? name)
    {
        if (!paths.All(devices.IsThere))
        {
            return errors.FavoritePathMissing;
        }

        var first = Path.GetFileName(Path.TrimEndingDirectorySeparator(paths[0]));
        return New(name ?? (paths.Count == 1 ? first : texts.Text("SeveralPaths", first, paths.Count - 1)), paths);
    }

    public Result<Favorite> OfPlace(string? id, string? folder, string? name)
    {
        if (id is null)
        {
            return errors.FavoriteEmpty;
        }

        var found = devices.Find(id);
        if (!found.Ok)
        {
            return found.Error;
        }

        var device = found.Data.Alias ?? found.Data.Name;
        folder = folder?.Trim('/', '\\') is { Length: > 0 } inside ? inside : null;
        return New(name ?? (folder is null ? device : texts.Text("FolderOnDevice", Path.GetFileName(folder), device)), []) with { Device = id, Folder = folder };
    }

    private static Favorite New(string name, IReadOnlyList<string> paths) => new(Guid.NewGuid().ToString("N"), name.Trim(), paths);
}
