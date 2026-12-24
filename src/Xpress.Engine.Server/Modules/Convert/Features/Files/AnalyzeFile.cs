using Xpress.Engine.Convert;
using Xpress.Engine.Server.Modules.Convert.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Convert.Features.Files;

/// <summary>Qué hay en un fichero y, con ese perfil, qué pistas irían, cuánto ocuparía y si se puede. No convierte nada.</summary>
internal sealed class AnalyzeFile : IEndpoint
{
    /// <param name="Audio">La pista elegida a mano; sin ella, la que toque por idioma.</param>
    /// <param name="Subtitle">Los subtítulos elegidos a mano, o «none»; sin ellos, los que toquen por idioma.</param>
    internal sealed record Request(string Source, ConvertProfile Profile, string? Audio = null, string? Subtitle = null);

    /// <param name="Media">Null si no se pudo leer.</param>
    /// <param name="Audio">La pista que iría.</param>
    /// <param name="Subtitle">Los subtítulos que irían.</param>
    /// <param name="Problem">Por qué no se puede; null si se puede.</param>
    internal sealed record Response(MediaFile? Media, SizeEstimate? Estimate, string? Audio, string? Subtitle, Problem? Problem);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/analyze", HandleAsync)
        .WithName("analyzeFile").WithSummary("What is inside a file and what it would become with a profile: tracks, size, and whether it can be done.")
        .Fails(StatusCodes.Status400BadRequest);

    private static async Task<Result<Response>> HandleAsync(Request request, ConvertEngine engine, ConvertErrors errors, CancellationToken cancel)
    {
        if (!Path.IsPathFullyQualified(request.Source))
        {
            return errors.Invalid("source");
        }

        if (errors.Check(request.Profile) is { } wrong)
        {
            return wrong;
        }

        var seen = await engine.AnalyzeAsync(new ConvertRequest(request.Source, "", request.Profile, request.Audio, request.Subtitle), cancel);
        return new Response(seen.Media, seen.Estimate, seen.Audio, seen.Subtitle, errors.Tell(seen.Problem, seen.Detail));
    }
}
