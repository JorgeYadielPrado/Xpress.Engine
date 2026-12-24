using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Work;

/// <summary>La lista de trabajo de un destino, entera y en su orden.</summary>
internal sealed class ListWork : IEndpoint
{
    /// <param name="Id">Para adelantarlo, moverlo o quitarlo; 0 si ya está copiado.</param>
    /// <param name="Path">Dentro del destino.</param>
    /// <param name="First">Se pidió copiarlo primero.</param>
    /// <param name="Code">Por qué falló, para decidir.</param>
    /// <param name="Reason">Lo mismo, para enseñarlo.</param>
    /// <param name="Source">El fichero de origen; null si ya estaba en el destino y no se sabe.</param>
    internal sealed record Item(long Id, string Path, long Length, WorkState State, bool First, ReasonCode? Code, string? Reason, string? Source);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/targets/{id:int}/work", HandleAsync)
        .WithName("listWork").WithSummary("The whole work list of a target, in order.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result<List<Item>>> HandleAsync(int id, CopyEngine engine, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok)
        {
            return target.Error;
        }

        return (await target.Data.WorkAsync()).Select(w => new Item(
            w.Id.Value, w.Path, w.Length, w.State, w.First, w.Code, w.Code is { } code ? Texts.Reason(code, w.Detail, engine.Culture) : null, w.Source)).ToList();
    }
}
