using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Changes;
using Xpress.Engine.Copy.Features.Inventory;

namespace Xpress.Engine.Copy;

/// <summary>
/// Permiso para tocar unas rutas de un destino mientras el motor copia (<see cref="CopyTarget.ChangeAsync"/>):
/// borrar, cambiar de nombre, mover. Hasta que se cierra no se escribe en ese destino: el fichero que iba a medias
/// espera y sigue después donde estaba. Al cerrarlo, el motor mira el disco y sus contadores dicen lo que hay. Hay que cerrarlo siempre.
/// </summary>
internal sealed class TargetChange : IAsyncDisposable
{
    private readonly ChangeTicket _ticket;
    private readonly IInbox _inbox;
    private readonly DiskCheck _disk;
    private readonly HashSet<string> _items;
    private readonly List<(string From, string To)> _renames = [];
    private int _ended;

    private TargetChange(ChangeTicket ticket, IInbox inbox, DiskCheck disk)
    {
        _ticket = ticket;
        _inbox = inbox;
        _disk = disk;
        _items = ticket.Items.ToHashSet(Paths.Comparer);
    }

    internal static async Task<TargetChange> StartAsync(ChangeTicket ticket, IInbox inbox, DiskCheck disk, CancellationToken cancel)
    {
        ObjectDisposedException.ThrowIf(!inbox.Post(new StartChange(ticket)), typeof(CopyEngine));
        ChangeRefusal? refusal;
        try
        {
            refusal = await ticket.Started.WaitAsync(cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            inbox.Post(new EndChange(ticket));
            throw;
        }
        return refusal is null ? new TargetChange(ticket, inbox, disk)
            : throw Texts.Error(m => new InvalidOperationException(m), refusal.Why, refusal.Detail);
    }

    /// <summary>
    /// Se cambió de nombre o de sitio un fichero o una carpeta: lo suyo sigue contando en su ruta nueva. Las dos
    /// rutas tienen que ser de las que se pidieron (o de dentro).
    /// </summary>
    public void Renamed(string from, string to) => _renames.Add((Reserved(from), Reserved(to)));

    private string Reserved(string path) => ChangeRules.Normalize(path) is { } inside && Paths.IsAt(_items.Contains, inside) ? inside
        : throw Texts.Error(m => new ArgumentException(m, nameof(path)), TextKey.PathNotReserved, path);

    /// <summary>Se terminó de tocar. Contesta lo que queda en el destino de la sesión.</summary>
    public async Task<InventoryTotals> EndAsync()
    {
        if (Interlocked.Exchange(ref _ended, 1) != 0)
        {
            return await _inbox.AskAsync(new GetInventory(_ticket.Target)).ConfigureAwait(false);
        }

        try
        {
            return await _disk.RunAsync(_ticket.Target, _ticket.Items, _renames, ChangedBy.App).ConfigureAwait(false);
        }
        finally
        {
            _inbox.Post(new EndChange(_ticket));
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Volatile.Read(ref _ended) != 0)
        {
            return;
        }

        try
        {
            await EndAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;   // el motor se cerró antes: ya no hay nada que contar
        }
    }
}
