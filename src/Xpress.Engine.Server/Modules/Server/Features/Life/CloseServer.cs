using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Server.Features.Life;

/// <summary>
/// Cierra el servidor bien: guarda, corta todo a la vez y quita lo que quedó a medias. Matar el proceso no lo hace, y en una memoria FAT32
/// Windows rellena entonces con ceros lo que faltaba de cada fichero. Contesta ya; ha terminado cuando el proceso acaba.
/// </summary>
internal sealed class CloseServer : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPost("/close", HandleAsync)
        .WithName("closeServer").WithSummary("Saves, stops everything at once and ends the process.");

    private static Task<Result> HandleAsync(IHostApplicationLifetime life)
    {
        life.StopApplication();
        return Task.FromResult(Result.Done);
    }
}
