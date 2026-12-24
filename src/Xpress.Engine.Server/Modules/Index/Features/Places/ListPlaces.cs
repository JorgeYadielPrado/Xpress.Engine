using Xpress.Engine.Index;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Index.Features.Places;

/// <summary>Los discos y carpetas del índice, y cómo está cada uno.</summary>
internal sealed class ListPlaces : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/places", HandleAsync)
        .WithName("listIndexPlaces").WithSummary("The disks and folders that are indexed, and how each one is.");

    private static Task<Result<List<PlaceInfo>>> HandleAsync(DiskIndex index)
    {
        return Task.FromResult<Result<List<PlaceInfo>>>(index.Places.ToList());
    }
}
