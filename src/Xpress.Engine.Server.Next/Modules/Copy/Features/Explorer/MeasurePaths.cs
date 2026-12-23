using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Explorer;

/// <summary>Cuánto ocupan unas cosas, con todo lo de dentro. Se corta si se deja de esperar.</summary>
internal sealed class MeasurePaths : IEndpoint
{
    internal sealed record Request(IReadOnlyList<string> Paths);

    /// <param name="Unread">Las carpetas en las que no se pudo mirar: con alguna, es «al menos».</param>
    internal sealed record Response(int Files, int Folders, long Bytes, int Unread);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/explorer/measure", HandleAsync)
        .WithName("measurePaths").WithSummary("How much some paths take; it stops when the request is aborted.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<Response>> HandleAsync(Request request, FileExplorer explorer, CancellationToken cancel)
    {
        var all = await explorer.MeasureAsync(request.Paths, cancel: cancel);
        return new Response(all.Files, all.Folders, all.Bytes, all.Unread);
    }
}
