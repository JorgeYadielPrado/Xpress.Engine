using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Sessions;

/// <summary>Lo que quedó sin terminar la vez anterior y las sesiones guardadas.</summary>
internal sealed class ListSessions : IEndpoint
{
    /// <param name="Unfinished">Lo de la vez anterior; no viene si no quedó nada.</param>
    internal sealed record Response(SessionView? Unfinished, IReadOnlyList<Named> Saved);

    internal sealed record Named(string Name, SessionView Session);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/sessions", HandleAsync)
        .WithName("listSessions").WithSummary("What was left unfinished last time and the saved sessions.");

    private static Task<Result<Response>> HandleAsync(SavedSessions sessions)
    {
        var unfinished = sessions.Unfinished;
        return Task.FromResult<Result<Response>>(new Response(unfinished.Ok ? SessionView.Of(unfinished.Data) : null, [.. sessions.Named().Select(s => new Named(s.Name, SessionView.Of(s.Session)))]));
    }
}
