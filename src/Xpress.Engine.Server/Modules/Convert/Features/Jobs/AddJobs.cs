using Xpress.Engine.Convert;
using Xpress.Engine.Server.Modules.Convert.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Convert.Features.Jobs;

/// <summary>Pone ficheros en la cola con un mismo perfil. Dónde sale cada uno y cómo se llama lo dice quien lo pide.</summary>
internal sealed class AddJobs : IEndpoint
{
    /// <param name="Output">La ruta completa del resultado, con su extensión. Su carpeta se crea si hace falta.</param>
    /// <param name="AudioTracks">Las pistas elegidas a mano, la principal primero; vacía, sin sonido; sin ella, las que toquen por idioma.</param>
    /// <param name="SubtitleTracks">Los subtítulos elegidos a mano, el principal primero; vacía, ninguno; sin ella, los que toquen por idioma.</param>
    internal sealed record File(
        string Source, string Output, IReadOnlyList<string>? AudioTracks = null, IReadOnlyList<string>? SubtitleTracks = null);

    /// <param name="Overwrite">Cambiar los que ya existan, cada uno cuando el nuevo está terminado.</param>
    /// <param name="ProfileName">Cómo se llama el perfil, para enseñarlo en la cola.</param>
    internal sealed record Request(IReadOnlyList<File> Files, ConvertProfile Profile, bool Overwrite = false, string? ProfileName = null);

    /// <param name="Id">Null si no se admitió.</param>
    /// <param name="Problem">Por qué no se admitió.</param>
    internal sealed record Item(string Source, Guid? Id, Problem? Problem);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/jobs", HandleAsync)
        .WithName("addConversions").WithSummary("Queues files to convert with one profile; tells which ones were not taken and why.")
        .Fails(StatusCodes.Status400BadRequest);

    private static Task<Result<List<Item>>> HandleAsync(Request request, ConvertEngine engine, ConvertErrors errors)
    {
        return Task.FromResult(Add(request, engine, errors));
    }

    private static Result<List<Item>> Add(Request request, ConvertEngine engine, ConvertErrors errors)
    {
        if (errors.Check(request.Profile) is { } wrong)
        {
            return wrong;
        }

        for (var at = 0; at < request.Files.Count; at++)
        {
            if (!Path.IsPathFullyQualified(request.Files[at].Source))
            {
                return errors.Invalid($"files[{at}].source");
            }

            if (!Path.IsPathFullyQualified(request.Files[at].Output))
            {
                return errors.Invalid($"files[{at}].output");
            }
        }

        var added = engine.Queue.Add(request.Files.Select(file => new ConvertRequest(
            file.Source, file.Output, request.Profile, file.AudioTracks, file.SubtitleTracks, request.Overwrite, request.ProfileName)));
        return added.Select(one => new Item(one.Source, one.Id, errors.Tell(one.Problem))).ToList();
    }
}
