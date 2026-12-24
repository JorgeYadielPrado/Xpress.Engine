using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Targets;

/// <summary>Vuelve a copiar lo que falló en un destino.</summary>
internal sealed class RetryTarget : IEndpoint
{
    /// <param name="Copy">La copia nueva; no viene si no había nada fallido.</param>
    internal sealed record Response(long? Copy);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/targets/{id:int}/retry", HandleAsync)
        .WithName("retryTarget").WithSummary("Copies again what failed in a target.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result<Response>> HandleAsync(int id, RunningCopies running, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok)
        {
            return target.Error;
        }

        var copy = await target.Data.RetryFailedAsync();
        if (copy is not null)
        {
            running.Add(copy);
        }

        return new Response(copy?.Id.Value);
    }
}
