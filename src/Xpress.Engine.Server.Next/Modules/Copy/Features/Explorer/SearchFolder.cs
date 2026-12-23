using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Explorer;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Explorer;

/// <summary>Busca por nombre en una carpeta y las de dentro. Se corta si se deja de esperar.</summary>
internal sealed class SearchFolder : IEndpoint
{
    /// <param name="Text">Unas palabras, o un patrón.</param>
    /// <param name="Limit">Cuántos como mucho; nunca más de 5.000.</param>
    internal sealed record Query(string Path, string Text, int Limit = 500, bool Hidden = false, bool Skipped = false);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/explorer/search", HandleAsync)
        .WithName("searchFolder").WithSummary("Finds by name inside a folder; it stops when the request is aborted.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<FoundView>> HandleAsync([AsParameters] Query query, FileExplorer explorer, CancellationToken cancel)
    {
        return FoundView.Of(await explorer.SearchAsync(query.Text, query.Path, new SearchOptions { Limit = query.Limit, Hidden = query.Hidden, Skipped = query.Skipped }, cancel));
    }
}
