using Xpress.Engine.Convert;
using Xpress.Engine.Convert.Media;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Files;

/// <summary>Lo que se puede convertir de unas rutas, con lo de dentro de las carpetas.</summary>
internal sealed class FindFiles : IEndpoint
{
    private const int _most = 5_000;

    /// <param name="Paths">Ficheros o carpetas.</param>
    internal sealed record Request(IReadOnlyList<string> Paths);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/files", HandleAsync)
        .WithName("findConvertible").WithSummary("What can be converted from some paths, looking inside the folders.");

    private static async Task<Result<FoundFiles>> HandleAsync(Request request, CancellationToken cancel)
    {
        return await Task.Run(() => ConvertEngine.Find(request.Paths, _most, cancel), cancel);
    }
}
