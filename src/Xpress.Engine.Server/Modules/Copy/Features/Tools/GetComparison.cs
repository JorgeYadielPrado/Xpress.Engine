using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Tools;

/// <summary>En qué se distinguen las dos carpetas, cuando ya se han comparado.</summary>
internal sealed class GetComparison : IEndpoint
{
    internal sealed record Response(string Left, string Right, IReadOnlyList<Item> All);

    /// <param name="Path">Desde la carpeta que se compara. Una carpeta que solo está en un lado sale una vez, sin lo de dentro.</param>
    internal sealed record Item(string Path, DifferenceKind Kind, EntryView? Left, EntryView? Right);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/tools/compare/{id:long}", HandleAsync)
        .WithName("getComparison").WithSummary("What a finished comparison found.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<Response>> HandleAsync(long id, RunningOperations operations)
    {
        var found = await operations.FoundAsync<Comparison>(id);
        if (!found.Ok)
        {
            return found.Error;
        }

        var (left, right, all) = found.Data;
        return new Response(left, right, [.. all.Select(d => new Item(d.Path, d.Kind, d.Left is { } l ? EntryView.Of(l) : null, d.Right is { } r ? EntryView.Of(r) : null))]);
    }
}
