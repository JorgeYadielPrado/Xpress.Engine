using Xpress.Engine.Convert;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Drafts;

/// <summary>Añade a lo que se prepara lo que se puede convertir de unas rutas. No espera a que se mire por dentro: eso lo cuenta el canal.</summary>
internal sealed class AddDrafts : IEndpoint
{
    private const int _most = 5_000;

    /// <param name="Paths">Ficheros o carpetas.</param>
    /// <param name="Folders">Solo lo que lleve alguno de estos nombres en su ruta; sin ninguno, todo.</param>
    internal sealed record Request(IReadOnlyList<string> Paths, IReadOnlyList<string>? Folders = null);

    /// <param name="Count">Cuántos había que se pueden convertir, también los que ya estaban.</param>
    /// <param name="IsCut">Había más de los que se admiten de una vez.</param>
    internal sealed record Response(int Count, bool IsCut);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/drafts", HandleAsync)
        .WithName("addDrafts").WithSummary("Adds what can be converted from some paths to the list being prepared, and answers before looking inside; the channel tells what is found.");

    /// <remarks>Sin cancelar: aunque quien lo pide se vaya, lo que pidió entra.</remarks>
    private static async Task<Result<Response>> HandleAsync(Request request, ConvertEngine engine)
    {
        var found = await Task.Run(() => ConvertEngine.Find(request.Paths, request.Folders, _most, CancellationToken.None));
        engine.Drafts.Add(found.Files.Select(file => (file, new DraftChoice())));
        return new Response(found.Files.Count, found.IsCut);
    }
}
