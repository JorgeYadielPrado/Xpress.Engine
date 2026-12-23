using Xpress.Engine.Copy.Next;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Changes;

/// <summary>Quitar una lista de cosas de un disco, en su orden, e insistir con lo que otro tiene cogido.</summary>
internal sealed class DeleteRun(Device device, Tally tally, Action<string>? recycle)
{
    private static readonly TimeSpan FirstWait = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(5);

    // Las carpetas que se quedan porque algo de dentro se queda: ya se dice de lo de dentro.
    private readonly HashSet<string> _staying = new(Paths.Comparer);

    public async Task RunAsync(IReadOnlyList<Item> pieces, CancellationToken cancel)
    {
        var left = await PassAsync([.. pieces.Select(p => (p, ""))], cancel).ConfigureAwait(false);
        // Justo después de copiar, el sistema o un antivirus pueden tener algo cogido un rato: se insiste con todo junto, cada vez más despacio.
        var wait = FirstWait;
        for (var waited = TimeSpan.Zero; left.Count > 0 && waited < device.Files.Editor.HeldFor; waited += wait, wait = wait * 2 < LongestWait ? wait * 2 : LongestWait)
        {
            if (!await device.IsHereAsync().ConfigureAwait(false)) break;   // se fue: esperando no vuelve
            await Task.Delay(wait, TimeProvider.System, cancel).ConfigureAwait(false);
            left = await PassAsync(left, cancel).ConfigureAwait(false);
        }
        foreach (var (item, why) in left) GiveUp(item, why);
    }

    /// <summary>Un intento con cada una. Contesta las que quedan, en el mismo orden.</summary>
    private async Task<List<(Item Item, string Why)>> PassAsync(List<(Item Item, string Why)> pieces, CancellationToken cancel)
    {
        List<(Item, string)> left = [];
        foreach (var (item, _) in pieces)
        {
            cancel.ThrowIfCancellationRequested();
            if (_staying.Contains(item.Path)) continue;
            try
            {
                await device.EditAsync(e => Remove(e, item)).ConfigureAwait(false);
                if (IsCounted(item)) tally.Done(item.Length);
            }
            catch (IOException e) { left.Add((item, e.Message)); }
            catch (Exception e) { GiveUp(item, e.Message); }   // sin permiso, o un error de la papelera: no se arregla esperando
        }
        return left;
    }

    private void Remove(IFileEditor editor, Item item)
    {
        if (recycle is null) editor.Delete(item);
        else recycle(item.Path);
    }

    private void GiveUp(Item item, string why)
    {
        if (_staying.Contains(item.Path)) return;
        tally.Failed(item.Path, why, IsCounted(item) ? 1 : 0);
        for (var folder = Path.GetDirectoryName(item.Path); folder is not null && _staying.Add(folder);) folder = Path.GetDirectoryName(folder);
    }

    /// <summary>Las carpetas que se vacían para borrarlas no se cuentan: se cuentan sus ficheros.</summary>
    private bool IsCounted(Item item) => recycle is not null || !item.IsFolder || item.IsLink;
}
