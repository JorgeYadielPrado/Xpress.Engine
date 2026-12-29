using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http.HttpResults;
using Xpress.Engine.Convert;
using Xpress.Engine.Server.Modules.Convert.Shared;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Drafts;

/// <summary>Lo que se prepara, en vivo: primero la lista entera y después solo lo que cambia, junto. Si se corta, se abre otra vez y viene entera.</summary>
internal sealed class WatchDrafts : IEndpoint
{
    /// <summary>Lo mínimo entre dos avisos: cientos de ficheros mirados son unos pocos avisos.</summary>
    private static readonly TimeSpan _every = TimeSpan.FromMilliseconds(400);

    /// <param name="IsReady">Se puede mandar ya: vale, o aún no se ha mirado y su perfil no deja fuera nada.</param>
    /// <param name="Look">Lo último que se supo, aunque se esté mirando otra vez; null si aún nada.</param>
    internal sealed record Item(string Source, string Relative, long Length, DraftChoice Choice, DraftState State, bool IsReady, Look? Look);

    /// <param name="IsAll">Es la lista entera: lo de antes no cuenta.</param>
    /// <param name="Common">El perfil de los que no tienen uno suyo.</param>
    /// <param name="Drafts">Los nuevos, que van al final, y los que cambiaron.</param>
    /// <param name="Gone">Los que ya no están. Se quitan antes de poner los otros.</param>
    internal sealed record Response(bool IsAll, string? Common, IReadOnlyList<Item> Drafts, IReadOnlyCollection<string> Gone);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/drafts/live", Handle)
        .WithName("watchDrafts").WithSummary("A channel that stays open with the files being prepared: the whole list first, then only what changes.");

    private static ServerSentEventsResult<Response> Handle(ConvertEngine engine, ConvertErrors errors, IHostApplicationLifetime server, CancellationToken cancel) =>
        TypedResults.ServerSentEvents(WatchAsync(engine, errors, server.ApplicationStopping, cancel));

    private static async IAsyncEnumerable<Response> WatchAsync(
        ConvertEngine engine, ConvertErrors errors, CancellationToken stopping, [EnumeratorCancellation] CancellationToken cancel)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(stopping, cancel);   // el canal no puede retener al servidor que se cierra
        using var watch = engine.Drafts.Watch();
        while (!end.IsCancellationRequested)
        {
            var waiting = watch.NextAsync(end.Token);
            await ((Task)waiting).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (!waiting.IsCompletedSuccessfully)
            {
                yield break;   // se cierra
            }

            var news = await waiting;
            yield return new Response(news.IsAll, news.Common, [.. news.Drafts.Select(one => new Item(
                one.Source, one.Relative, one.Length, one.Choice, one.State, one.IsReady, one.Analysis is { } seen ? Look.Of(seen, errors) : null))], news.Gone);
            await Task.Delay(_every, end.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
