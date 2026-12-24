using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Shares;

/// <summary>Quita una carpeta de red. Lo que haya en ella no se toca.</summary>
internal sealed class RemoveShare : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapDelete("/shares", HandleAsync)
        .WithName("removeShare").WithSummary("Removes a network folder; nothing in it is touched.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result<List<ShareView>>> HandleAsync(string path, NetworkShares shares, CopyErrors errors)
    {
        if (!await shares.RemoveAsync(Path.TrimEndingDirectorySeparator(path.Trim())))
        {
            return errors.ShareNotFound;
        }

        return ShareView.Of(shares);
    }
}
