using Xpress.Engine.Index;
using Xpress.Engine.Server.Modules.Index.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Index.Features.Places;

/// <summary>Lo lee entero otra vez. No hace falta casi nunca: se entera solo de lo que cambia.</summary>
internal sealed class RefreshPlace : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPost("/places/{id}/refresh", HandleAsync)
        .WithName("refreshIndexPlace").WithSummary("Reads an indexed disk or folder again from scratch.")
        .Fails(StatusCodes.Status404NotFound);

    private static Task<Result> HandleAsync(Guid id, DiskIndex index, IndexErrors errors)
    {
        return Task.FromResult(index.Refresh(id) ? Result.Done : errors.PlaceNotFound);
    }
}
