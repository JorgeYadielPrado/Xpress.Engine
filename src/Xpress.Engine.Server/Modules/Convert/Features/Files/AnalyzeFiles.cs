using Xpress.Engine.Convert;
using Xpress.Engine.Convert.Drafts;
using Xpress.Engine.Server.Modules.Convert.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Convert.Features.Files;

/// <summary>Qué hay en unos ficheros y, con un perfil, qué pistas irían, cuánto ocuparían y si merece la pena. No convierte nada ni toca la lista.</summary>
internal sealed class AnalyzeFiles : IEndpoint
{
    /// <param name="Profile">El perfil y lo que deja fuera.</param>
    internal sealed record Request(IReadOnlyList<string> Sources, DraftProfile Profile);

    /// <param name="State">Nunca «reading»: ya está mirado.</param>
    internal sealed record Item(string Source, DraftState State, Look Look);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/analyze", HandleAsync)
        .WithName("analyzeFiles").WithSummary("What is inside some files and what they would become with a profile: tracks, size, and whether it can be done and is worth it.")
        .Fails(StatusCodes.Status400BadRequest);

    private static async Task<Result<List<Item>>> HandleAsync(Request request, ConvertEngine engine, ConvertErrors errors, CancellationToken cancel)
    {
        if (request.Sources.Any(source => !Path.IsPathFullyQualified(source)))
        {
            return errors.Invalid("sources");
        }

        if (errors.Check(request.Profile.Profile) is { } wrong)
        {
            return wrong;
        }

        var seen = await engine.AnalyzeAsync([.. request.Sources.Select(source => new ConvertRequest(source, "", request.Profile.Profile))], cancel);
        return request.Sources.Zip(seen, (source, one) => new Item(source, Worth.Of(one, request.Profile, isForced: false), Look.Of(one, errors))).ToList();
    }
}
