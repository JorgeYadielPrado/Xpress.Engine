using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Explorer;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Explorer;

/// <summary>Todos los ficheros de una carpeta y las de dentro en una sola lista. Se corta si se deja de esperar.</summary>
internal sealed class FlattenFolder : IEndpoint
{
    internal sealed record Query(string Path, Choice<SortBy> Sort = default, bool Descending = false, bool Hidden = false, bool Skipped = false, string? Filter = null);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/explorer/flatten", HandleAsync)
        .WithName("flattenFolder").WithSummary("Every file inside a folder, in one list; it stops when the request is aborted.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<FoundView>> HandleAsync([AsParameters] Query query, FileExplorer explorer, CancellationToken cancel)
    {
        var options = new ViewOptions { Sort = query.Sort, Descending = query.Descending, Hidden = query.Hidden, Skipped = query.Skipped, Filter = query.Filter };
        return FoundView.Of(await explorer.FlattenAsync(query.Path, options, cancel));
    }
}
