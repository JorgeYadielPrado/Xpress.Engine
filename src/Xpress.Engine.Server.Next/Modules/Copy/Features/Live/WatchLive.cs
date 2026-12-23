using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Live;

/// <summary>
/// El canal en vivo: la app lo deja abierto y el servidor le avisa. Lo primero que llega es la foto entera; después, solo
/// cuando algo cambia. Si se corta, se abre otra vez y la foto lo pone todo al día.
/// </summary>
internal sealed class WatchLive : IEndpoint
{
    /// <summary>Lo mínimo entre dos avisos: lo que la app tardaba en volver a preguntar.</summary>
    private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(400);

    /// <summary>Lo más que se cuenta de una vez: con miles de ficheros pequeños por segundo, lo último.</summary>
    private const int MaxHappened = 300;

    /// <param name="Snapshot">Cómo está todo; no viene si sigue igual.</param>
    /// <param name="Happened">Lo que pasó desde el aviso anterior, en orden.</param>
    internal sealed record Response(SnapshotView? Snapshot, IReadOnlyList<Happening> Happened);

    /// <param name="Kind">Qué fue (el nombre del evento del motor), para decidir.</param>
    /// <param name="Text">Su frase, para enseñarla.</param>
    internal sealed record Happening(DateTimeOffset At, string Kind, string Text);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/live", Handle)
        .WithName("watchLive").WithSummary("A channel that stays open: the whole picture first, then only what changes.");

    private static ServerSentEventsResult<Response> Handle(CopyEngine engine, SeenDevices devices, IOptions<JsonOptions> json, IHostApplicationLifetime server, CancellationToken cancel) =>
        TypedResults.ServerSentEvents(WatchAsync(engine, devices, json.Value.SerializerOptions, server.ApplicationStopping, cancel));

    private static async IAsyncEnumerable<Response> WatchAsync(
        CopyEngine engine, SeenDevices devices, JsonSerializerOptions json, CancellationToken stopping, [EnumeratorCancellation] CancellationToken cancel)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(stopping, cancel);   // el canal no puede retener al servidor que se cierra
        using var events = engine.OpenEvents();
        byte[] sent = [];
        while (!end.IsCancellationRequested)
        {
            var happened = await ReadAsync(engine, events);
            var snapshot = await SnapshotView.TakeAsync(engine, devices);
            var now = JsonSerializer.SerializeToUtf8Bytes(snapshot, json);
            var same = now.AsSpan().SequenceEqual(sent);
            sent = now;
            if (!same || happened.Count > 0) yield return new Response(same ? null : snapshot, happened);
            await Task.Delay(Every, end.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private static async Task<IReadOnlyList<Happening>> ReadAsync(CopyEngine engine, EventFeed events)
    {
        var last = new Queue<CopyEvent>();
        while (events.TryRead(out var e))
        {
            if (e is FileStarted) continue;   // lo que se copia ya sale en la foto
            if (last.Count == MaxHappened) last.Dequeue();
            last.Enqueue(e);
        }
        var happened = new List<Happening>(last.Count);
        foreach (var e in last) happened.Add(new Happening(e.At, e.GetType().Name, await engine.DescribeAsync(e)));
        return happened;
    }
}
