using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Explorer;

/// <summary>Las carpetas que tiene abiertas la app: lo que otros programas cambien en ellas sale por el canal. Se pide antes de leerlas.</summary>
internal sealed class WatchFolders : IEndpoint
{
    /// <param name="Folders">Todas; la que ya no esté deja de mirarse.</param>
    internal sealed record Request(IReadOnlyList<string> Folders);

    public void Map(IEndpointRouteBuilder api) => api.MapPut("/explorer/watched", HandleAsync)
        .WithName("watchFolders").WithSummary("The folders the app has open: their changes come through the live channel.")
        .Fails(StatusCodes.Status400BadRequest);

    private static async Task<Result> HandleAsync(Request request, OpenFolders open)
    {
        await open.SetAsync(request.Folders);
        return Result.Done;
    }
}
