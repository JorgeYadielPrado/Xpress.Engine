using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Copy;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Computers;

/// <summary>
/// Lo que otro equipo puede leer de este: solo lo que se le dio y lo de dentro. Se guarda, que si la app se cierra a mitad de una copia, al
/// abrirla el otro sigue.
/// </summary>
internal sealed class GivenPaths(CopyFolders folders, IOptions<JsonOptions> json, CopyEngine engine)
{
    private readonly JsonStore<List<string>> _all = new(folders.Given, json.Value.SerializerOptions, saved => saved ?? []);

    /// <summary>Contesta cómo se llama cada cosa para el otro.</summary>
    public async Task<IReadOnlyList<string>> AddAsync(IReadOnlyList<string> paths)
    {
        List<string> full = [.. paths.Select(DevicePath.Full)];
        await _all.ChangeAsync(all => [.. all.Union(full, Paths.Comparer)]);
        return [.. full.Select(NameOf)];
    }

    /// <param name="name">Null: todo.</param>
    public Task RemoveAsync(string? name) => _all.ChangeAsync(all => name is null ? [] : [.. all.Where(p => !Paths.Comparer.Equals(NameOf(p), name))]);

    /// <summary>Dónde está eso. Null si no se le dio. De un disco del que se le dio algo, su raíz: solo para saber si sigue ahí.</summary>
    public string? Find(string name, bool orDisk = false)
    {
        foreach (var path in _all.Current)
        {
            var its = NameOf(path);
            if (Paths.Comparer.Equals(its, name))
            {
                return path;
            }

            if (GivenNames.Rest(name, its) is { } inside)
            {
                return Path.Combine(path, inside);
            }

            if (orDisk && engine.VolumeOf(path) is var disk && Paths.Comparer.Equals(GivenNames.DiskOf(disk), name))
            {
                return disk;
            }
        }

        return null;
    }

    private string NameOf(string path) => GivenNames.Of(engine.VolumeOf(path), path);
}
