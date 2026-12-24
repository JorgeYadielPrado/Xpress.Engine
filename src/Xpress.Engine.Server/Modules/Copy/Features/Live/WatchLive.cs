using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Copy;
using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Features.Live;

/// <summary>
/// El canal en vivo: la app lo deja abierto y el servidor le avisa. Lo primero que llega es la foto entera; después, solo
/// cuando algo cambia. Si se corta, se abre otra vez y la foto lo pone todo al día.
/// </summary>
internal sealed class WatchLive : IEndpoint
{
    /// <summary>Lo mínimo entre dos avisos: lo que la app tardaba en volver a preguntar.</summary>
    private static readonly TimeSpan _every = TimeSpan.FromMilliseconds(400);

    /// <summary>Lo más que se cuenta de una vez: con miles de ficheros pequeños por segundo, lo último.</summary>
    private const int _maxHappened = 300;

    /// <param name="Snapshot">Cómo está todo; no viene si sigue igual.</param>
    /// <param name="Happened">Lo que pasó desde el aviso anterior, en orden.</param>
    /// <param name="ChangedFolders">Las carpetas que hay que volver a leer si se están enseñando.</param>
    internal sealed record Response(SnapshotView? Snapshot, IReadOnlyList<Happening> Happened, IReadOnlyCollection<string> ChangedFolders);

    /// <param name="Kind">Qué fue (el nombre del evento del motor), para decidir.</param>
    /// <param name="Text">Su frase, para enseñarla.</param>
    internal sealed record Happening(DateTimeOffset At, string Kind, string Text);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/live", Handle)
        .WithName("watchLive").WithSummary("A channel that stays open: the whole picture first, then only what changes.");

    private static ServerSentEventsResult<Response> Handle(CopyEngine engine, SnapshotTaker snapshots, FileExplorer explorer, IOptions<JsonOptions> json, IHostApplicationLifetime server, CancellationToken cancel) =>
        TypedResults.ServerSentEvents(WatchAsync(engine, snapshots, explorer, json.Value.SerializerOptions, server.ApplicationStopping, cancel));

    private static async IAsyncEnumerable<Response> WatchAsync(
        CopyEngine engine, SnapshotTaker snapshots, FileExplorer explorer, JsonSerializerOptions json, CancellationToken stopping, [EnumeratorCancellation] CancellationToken cancel)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(stopping, cancel);   // el canal no puede retener al servidor que se cierra
        using var events = engine.OpenEvents();
        await using var folders = new ChangedFolders(explorer);
        byte[] sent = [];
        while (!end.IsCancellationRequested)
        {
            var happened = await ReadAsync(engine, events);
            var changed = folders.Take();
            var snapshot = await snapshots.TakeAsync();
            var now = JsonSerializer.SerializeToUtf8Bytes(snapshot, json);
            var same = now.AsSpan().SequenceEqual(sent);
            sent = now;
            if (!same || happened.Count + changed.Count > 0)
            {
                yield return new Response(same ? null : snapshot, happened, changed);
            }

            await Task.Delay(_every, end.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private static async Task<IReadOnlyList<Happening>> ReadAsync(CopyEngine engine, EventFeed events)
    {
        var last = new Queue<CopyEvent>();
        while (events.TryRead(out var e))
        {
            if (e is FileStarted)
            {
                continue;   // lo que se copia ya sale en la foto
            }

            if (last.Count == _maxHappened)
            {
                last.Dequeue();
            }

            last.Enqueue(e);
        }
        var happened = new List<Happening>(last.Count);
        foreach (var e in last)
        {
            happened.Add(new Happening(e.At, e.GetType().Name, await engine.DescribeAsync(e)));
        }

        return happened;
    }
}
