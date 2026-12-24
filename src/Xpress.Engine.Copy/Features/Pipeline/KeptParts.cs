using System.Collections.Concurrent;
using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Pipeline;

/// <summary>Un fichero a medio escribir que espera a que su destino siga.</summary>
/// <param name="Source">Cómo era el origen: si cambia, lo escrito no vale.</param>
internal sealed record KeptPart(FileWriting Writing, Stamp Source);

/// <summary>
/// Los parciales de destinos parados un momento (alguien borra en ellos) que soltaron su lectura para no estorbar a los demás (<see cref="MakeWay"/>). Siguen abiertos: al
/// volver se leen desde el byte en que iban. Pieza hoja segura entre hilos.
/// </summary>
internal sealed class KeptParts(BackgroundWork work, IInbox inbox)
{
    private readonly ConcurrentDictionary<TransferId, KeptPart> _parts = new();

    public void Register(Routes routes) => routes.Effect<DropKept>(drop => work.Track(DropAsync(drop)));

    public void Keep(TransferId id, KeptPart part) => _parts[id] = part;

    public KeptPart? Take(TransferId id) => _parts.TryRemove(id, out var part) ? part : null;

    private async Task DropAsync(DropKept drop)
    {
        await Task.Yield();   // fuera del hilo del coordinador
        try
        {
            if (Take(drop.Id) is { } kept)
            {
                await kept.Writing.QuitAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            if (drop.Report)
            {
                inbox.Post(new WriteFailed(drop.Id, ReasonCode.Other, null, Cancelled: true));
            }
        }
    }

    /// <summary>Al cerrar el motor: no queda ninguno a medias.</summary>
    public Task DropAllAsync() => Task.WhenAll(_parts.Keys.Select(id => DropAsync(new DropKept(id))));
}
