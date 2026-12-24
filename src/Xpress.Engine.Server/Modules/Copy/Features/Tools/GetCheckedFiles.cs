using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Tools;

/// <summary>Los ficheros comprobados.</summary>
internal sealed class GetCheckedFiles : IEndpoint
{
    /// <param name="Problem">Por qué no se pudo leer.</param>
    internal sealed record Response(string Path, bool IsRight, string? Problem);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/tools/checksums/check/{id:long}", HandleAsync)
        .WithName("getCheckedFiles").WithSummary("The checked files.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<List<Response>>> HandleAsync(long id, RunningOperations operations)
    {
        var found = await operations.FoundAsync<IReadOnlyList<CheckedFile>>(id);
        if (!found.Ok)
        {
            return found.Error;
        }

        return found.Data.Select(f => new Response(f.Path, f.IsRight, f.Problem)).ToList();
    }
}
