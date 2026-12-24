using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Work;

/// <summary>Quita de lo copiado unas rutas sin tocar el disco: para lo que ya no está, con el destino desconectado.</summary>
internal sealed class ForgetWork : IEndpoint
{
    /// <param name="Paths">Dentro del destino; de una carpeta, todo lo suyo.</param>
    internal sealed record Request(IReadOnlyList<string> Paths);

    internal sealed record Response(int Forgotten);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/targets/{id:int}/work/forget", HandleAsync)
        .WithName("forgetWork").WithSummary("Takes copied paths off the list without touching the disk.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static async Task<Result<Response>> HandleAsync(int id, Request request, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok)
        {
            return target.Error;
        }

        return new Response(await target.Data.ForgetDeliveredAsync(request.Paths));
    }
}
