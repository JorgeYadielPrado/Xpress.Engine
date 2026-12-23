using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Features.Shares;

/// <summary>Las carpetas de red añadidas y si responden.</summary>
internal sealed class ListShares : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/shares", HandleAsync)
        .WithName("listShares").WithSummary("The network folders added, and whether they answer.");

    private static Task<Result<List<ShareView>>> HandleAsync(NetworkShares shares)
    {
        return Task.FromResult<Result<List<ShareView>>>(ShareView.Of(shares));
    }
}
