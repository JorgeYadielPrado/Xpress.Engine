using Xpress.Engine.Convert;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Drafts;

/// <summary>Quita ficheros de lo que se prepara. Lo que aún no se había mirado ya no se mira.</summary>
internal sealed class RemoveDrafts : IEndpoint
{
    /// <param name="Sources">Sus rutas; los que ya no están no cuentan.</param>
    internal sealed record Request(IReadOnlyList<string> Sources);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/drafts/remove", HandleAsync)
        .WithName("removeDrafts").WithSummary("Takes files off the list being prepared; the files themselves are not touched.");

    private static Task<Result> HandleAsync(Request request, ConvertEngine engine)
    {
        engine.Drafts.Remove(request.Sources);
        return Task.FromResult(Result.Done);
    }
}
