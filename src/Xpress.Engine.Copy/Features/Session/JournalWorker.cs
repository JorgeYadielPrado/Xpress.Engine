using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Session;

/// <summary>
/// Guarda la sesión en su sitio, de una en una y sin tocar la copia. Un error de disco no para nada: se vuelve
/// a intentar. <see cref="SaveLastAsync"/> es la de cerrar: después ya no se guarda nada más.
/// </summary>
internal sealed class JournalWorker(ProbeKit kit, IJournalStore? store) : IDisposable
{
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _closingLimit = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _turn = new(1);
    private bool _closed;

    public void Register(Routes routes) => routes.Effect<SaveSession>(_ => kit.Work.Track(SaveAsync()));

    private async Task SaveAsync()
    {
        await _turn.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_closed)
            {
                return;
            }

            var started = kit.Time.GetTimestamp();
            var saved = await StoreAsync(new CollectSession(ToSave: true), _limit).ConfigureAwait(false);
            kit.Inbox.Post(new SessionSaved(saved, kit.Time.GetElapsedTime(started)));
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Lo que hay ahora, antes de cortar nada.</summary>
    public async Task SaveLastAsync()
    {
        if (store is null)
        {
            return;
        }
        // Si el guardado de antes está colgado, no se espera por él.
        if (!await _turn.WaitAsync(_closingLimit).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            _closed = true;
            await StoreAsync(new CollectSession(ToSave: true, Closing: true), _closingLimit).ConfigureAwait(false);
        }
        finally
        {
            _turn.Release();
        }
    }

    private async Task<bool> StoreAsync(CollectSession collect, TimeSpan limit)
    {
        var draft = await kit.Inbox.AskAsync(collect).ConfigureAwait(false);
        var (answered, saved) = await kit.TryAsync(() =>
        {
            if (draft.Build(kit.Time.GetUtcNow()) is { } session)
            {
                store!.Save(session);
            }
            else
            {
                store!.Clear();
            }

            return true;
        }, limit).ConfigureAwait(false);
        return answered && saved;
    }

    public void Dispose() => _turn.Dispose();
}
