using Xpress.Engine.Convert;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Drafts;

/// <summary>Cambia lo elegido a mano en unos ficheros de los que se preparan. Los que salgan de otra manera se vuelven a mirar solos.</summary>
internal sealed class ChooseForDrafts : IEndpoint
{
    /// <param name="Choices">Por su ruta, todo lo elegido: lo que no se diga queda sin elegir. Los que ya no están no cuentan.</param>
    internal sealed record Request(IReadOnlyDictionary<string, DraftChoice> Choices);

    public void Map(IEndpointRouteBuilder api) => api.MapPut("/drafts/choices", HandleAsync)
        .WithName("chooseForDrafts").WithSummary("Changes what is chosen for some of the files being prepared: profile, tracks, and whether to convert them anyway.");

    private static Task<Result> HandleAsync(Request request, ConvertEngine engine)
    {
        engine.Drafts.Choose(request.Choices);
        return Task.FromResult(Result.Done);
    }
}
