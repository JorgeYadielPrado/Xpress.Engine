using System.Runtime.CompilerServices;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Views;

/// <summary>Una carpeta por la que se pasa.</summary>
/// <param name="Items">Null si no se pudo mirar.</param>
/// <param name="Why">Por qué no se pudo.</param>
internal sealed record Walked(string Folder, IReadOnlyList<Item>? Items, string? Why = null);

/// <summary>Cómo se recorre.</summary>
/// <param name="Read">De dónde sale lo que tiene cada carpeta. Null si no se sabe o ya no está.</param>
/// <param name="Enters">En qué carpetas se entra, además de la primera.</param>
/// <param name="Levels">Hasta cuántas por debajo de la primera.</param>
internal sealed record Walk(Func<string, Task<IReadOnlyList<Item>?>> Read, Func<Item, bool> Enters, int Levels = int.MaxValue);

/// <summary>
/// Pasa por una carpeta y todas las de dentro, una a una, de las de arriba a las más hondas. No sigue los enlaces ni entra en otro disco
/// montado dentro. En la que no se puede mirar, sigue con las demás; si el disco no contesta, lanza.
/// </summary>
internal sealed class Walker(DeviceTable devices)
{
    public async IAsyncEnumerable<Walked> WalkAsync(Device device, string folder, Walk walk, [EnumeratorCancellation] CancellationToken cancel)
    {
        var open = new Queue<(string Path, int Level)>([(folder, 0)]);
        while (open.TryDequeue(out var next))
        {
            cancel.ThrowIfCancellationRequested();
            var walked = await ReadAsync(next.Path, walk).ConfigureAwait(false);
            yield return walked;
            if (next.Level >= walk.Levels)
            {
                continue;
            }

            foreach (var item in walked.Items ?? [])
            {
                if (item is { IsFolder: true, IsLink: false } && walk.Enters(item) && devices.Of(item.Path) == device)
                {
                    open.Enqueue((item.Path, next.Level + 1));
                }
            }
        }
    }

    private static async Task<Walked> ReadAsync(string folder, Walk walk)
    {
        try
        {
            return new Walked(folder, await walk.Read(folder).ConfigureAwait(false));
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException and not NoAnswerException) { return new Walked(folder, null, e.Message); }
    }
}
