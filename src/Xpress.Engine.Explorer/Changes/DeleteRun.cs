using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Changes;

/// <summary>Quitar una lista de cosas de un disco, en su orden, e insistir con lo que otro tiene cogido.</summary>
internal sealed class DeleteRun(Device device, Tally tally, Action<string>? recycle)
{
    private static readonly TimeSpan _firstWait = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan _longestWait = TimeSpan.FromSeconds(5);

    // Lo que se queda y las carpetas que lo contienen: de estas no se dice nada, ya se dijo de lo de dentro.
    private readonly HashSet<string> _staying = new(Paths.Comparer);

    public async Task RunAsync(IReadOnlyList<Item> pieces, CancellationToken cancel)
    {
        var left = await PassAsync([.. pieces.Select(p => (p, ""))], cancel).ConfigureAwait(false);
        // Justo después de copiar, el sistema o un antivirus pueden tener algo cogido un rato: se insiste con todo junto, cada vez más despacio.
        var wait = _firstWait;
        for (var waited = TimeSpan.Zero; left.Count > 0 && waited < device.HeldFor; waited += wait, wait = wait * 2 < _longestWait ? wait * 2 : _longestWait)
        {
            if (!await device.IsHereAsync().ConfigureAwait(false))
            {
                break;   // se fue: esperando no vuelve
            }

            await Task.Delay(wait, TimeProvider.System, cancel).ConfigureAwait(false);
            left = await PassAsync(left, cancel).ConfigureAwait(false);
        }
        foreach (var (item, why) in left)
        {
            GiveUp(item, why);
        }
    }

    /// <summary>Un intento con cada una. Contesta las que quedan, en el mismo orden.</summary>
    private async Task<List<(Item Item, string Why)>> PassAsync(List<(Item Item, string Why)> pieces, CancellationToken cancel)
    {
        List<(Item, string)> left = [];
        foreach (var (item, _) in pieces)
        {
            cancel.ThrowIfCancellationRequested();
            if (_staying.Contains(item.Path))
            {
                continue;
            }

            try
            {
                await device.DeleteAsync(item, recycle).ConfigureAwait(false);
                if (IsCounted(item))
                {
                    tally.Done(item.Length);
                }
            }
            catch (IOException e) { left.Add((item, e.Message)); }
            catch (Exception e) { GiveUp(item, e.Message); }   // sin permiso, o un error de la papelera: no se arregla esperando
        }
        return left;
    }

    /// <summary>Eso se queda, y las carpetas que lo contienen también.</summary>
    public void GiveUp(Item item, string why)
    {
        if (_staying.Contains(item.Path))
        {
            return;
        }

        tally.Failed(item.Path, why, IsCounted(item) ? 1 : 0);
        for (var folder = item.Path; folder is not null && _staying.Add(folder);)
        {
            folder = FilePath.Parent(folder);
        }
    }

    /// <summary>Las carpetas que se vacían para borrarlas no se cuentan: se cuentan sus ficheros.</summary>
    private bool IsCounted(Item item) => recycle is not null || !item.IsFolder || item.IsLink;
}
