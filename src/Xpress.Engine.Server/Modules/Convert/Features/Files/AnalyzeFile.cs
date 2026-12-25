using Xpress.Engine.Convert;
using Xpress.Engine.Server.Modules.Convert.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Convert.Features.Files;

/// <summary>Qué hay en un fichero y, con ese perfil, qué pistas irían, cuánto ocuparía y si se puede. No convierte nada.</summary>
internal sealed class AnalyzeFile : IEndpoint
{
    /// <param name="AudioTracks">Las pistas elegidas a mano, la principal primero; vacía, sin sonido; sin ella, las que toquen por idioma.</param>
    /// <param name="SubtitleTracks">Los subtítulos elegidos a mano, el principal primero; vacía, ninguno; sin ella, los que toquen por idioma.</param>
    internal sealed record Request(string Source, ConvertProfile Profile, IReadOnlyList<string>? AudioTracks = null, IReadOnlyList<string>? SubtitleTracks = null);

    /// <param name="Media">Null si no se pudo leer.</param>
    /// <param name="AudioTracks">Las pistas que irían, la principal primero.</param>
    /// <param name="SubtitleTracks">Los subtítulos que irían, el principal primero.</param>
    /// <param name="Problem">Por qué no se puede; null si se puede.</param>
    internal sealed record Response(
        MediaFile? Media, SizeEstimate? Estimate, IReadOnlyList<string> AudioTracks, IReadOnlyList<string> SubtitleTracks, Problem? Problem);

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

        var seen = await engine.AnalyzeAsync(new ConvertRequest(request.Source, "", request.Profile, request.AudioTracks, request.SubtitleTracks), cancel);
        return new Response(seen.Media, seen.Estimate, seen.AudioTracks ?? [], seen.SubtitleTracks ?? [], errors.Tell(seen.Problem, seen.Detail));
    }
}
