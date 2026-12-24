using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Tools;

/// <summary>Los repetidos que se encontraron, primero los que más ocupan de más.</summary>
internal sealed class GetDuplicates : IEndpoint
{
    /// <param name="Unread">Lo que no se pudo leer: puede haber más.</param>
    internal sealed record Response(IReadOnlyList<Group> Groups, IReadOnlyList<Failure> Unread);

    /// <param name="Spare">Lo que se gana dejando uno.</param>
    internal sealed record Group(long Length, long Spare, IReadOnlyList<EntryView> Files);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/tools/duplicates/{id:long}", HandleAsync)
        .WithName("getDuplicates").WithSummary("The duplicates found.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<Response>> HandleAsync(long id, RunningOperations operations)
    {
        var found = await operations.FoundAsync<Duplicates>(id);
        if (!found.Ok)
        {
            return found.Error;
        }

        return new Response([.. found.Data.Groups.Select(g => new Group(g.Length, g.Spare, EntryView.Of(g.Files)))], Failure.Of(found.Data.Unread));
    }
}
