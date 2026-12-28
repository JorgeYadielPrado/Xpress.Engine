using Xpress.Engine.Convert;
using Xpress.Engine.Convert.Media;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Files;

/// <summary>Lo que se puede convertir de unas rutas, con lo de dentro de las carpetas.</summary>
internal sealed class FindFiles : IEndpoint
{
    private const int _most = 5_000;

    /// <param name="Paths">Ficheros o carpetas.</param>
    /// <param name="Folders">Solo lo que lleve alguno de estos nombres en su ruta, sin mirar mayúsculas ni tildes; sin ninguno, todo.</param>
    internal sealed record Request(IReadOnlyList<string> Paths, IReadOnlyList<string>? Folders = null);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/files", HandleAsync)
        .WithName("findConvertible").WithSummary("What can be converted from some paths, looking inside the folders; with folder names, only what has one of them in its path.");

    private static async Task<Result<FoundFiles>> HandleAsync(Request request, CancellationToken cancel)
    {
        return await Task.Run(() => ConvertEngine.Find(request.Paths, request.Folders, _most, cancel), cancel);
    }
}
