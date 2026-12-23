using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Shares;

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
