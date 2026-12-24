using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.NoRoom;

/// <summary>Lo que no cupo en un destino.</summary>
internal sealed class ListNoRoom : IEndpoint
{
    /// <param name="Path">Dentro del destino.</param>
    /// <param name="Source">El fichero de origen.</param>
    internal sealed record Item(long Id, string Path, string Source, long Length);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/targets/{id:int}/no-room", HandleAsync)
        .WithName("listNoRoom").WithSummary("What did not fit in a target.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result<List<Item>>> HandleAsync(int id, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok)
        {
            return target.Error;
        }

        return (await target.Data.NoRoom.ItemsAsync()).Select(f => new Item(f.Id.Value, f.Path, f.Source, f.Length)).ToList();
    }
}
