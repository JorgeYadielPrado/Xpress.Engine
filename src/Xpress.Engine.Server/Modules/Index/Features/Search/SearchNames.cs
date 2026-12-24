using Xpress.Engine.Index;
using Xpress.Engine.Server.Modules.Index.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Index.Features.Search;

/// <summary>Busca por nombre en todo lo indexado, también en lo que no está conectado.</summary>
internal sealed class SearchNames : IEndpoint
{
    private const int _most = 5_000;

    /// <param name="Text">Unas palabras, en cualquier orden, sin importar tildes ni mayúsculas. Con <c>*</c> o <c>?</c>, la palabra es el nombre entero.</param>
    /// <param name="Place">Solo en ese sitio.</param>
    /// <param name="Limit">Cuántos como mucho; nunca más de 5.000.</param>
    /// <param name="InPath">También lo que solo tiene las palabras en sus carpetas.</param>
    internal sealed record Query(
        string Text, Choice<EntryKind>? Kind = null, Guid? Place = null, long? MinLength = null, long? MaxLength = null, Choice<FoundOrder>? Order = null, bool Descending = false, int Limit = 200,
        bool InPath = false);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/search", HandleAsync)
        .WithName("searchIndex").WithSummary("Finds by name in everything indexed, also on what is not connected. A word with * (anything) or ? (one letter) is the whole name: *.mp4.")
        .Fails(StatusCodes.Status400BadRequest);

    private static async Task<Result<Found>> HandleAsync([AsParameters] Query query, DiskIndex index, IndexErrors errors, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(query.Text))
        {
            return errors.SearchEmpty;
        }

        return await Task.Run(() => index.Search(new IndexQuery(query.Text)
        {
            Kind = query.Kind?.Value,
            Place = query.Place,
            MinLength = query.MinLength,
            MaxLength = query.MaxLength,
            Order = query.Order?.Value ?? FoundOrder.Best,
            Descending = query.Descending,
            InPath = query.InPath,
            Limit = Math.Clamp(query.Limit, 1, _most),
        }), cancel);
    }
}
