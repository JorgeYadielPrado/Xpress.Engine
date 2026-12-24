using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Tools;

/// <summary>Cómo quedarían los nombres con una regla, y cuáles no se puede y por qué. No cambia nada.</summary>
internal sealed class PreviewRenames : IEndpoint
{
    /// <param name="Template">El nombre, sin extensión: «{name}», «{n:000}», «{date:yyyy-MM-dd}», «{folder}».</param>
    /// <param name="Find">Lo que se quita del nombre que tenía.</param>
    /// <param name="Replace">Lo que se pone en su lugar.</param>
    /// <param name="IsRegex">«find» es una expresión regular.</param>
    /// <param name="Extension">La nueva, sin punto; vacía, ninguna. Sin ella, la que tenía.</param>
    /// <param name="Start">El primer número.</param>
    /// <param name="Step">Cuánto sube cada vez.</param>
    internal sealed record Request(
        IReadOnlyList<string> Paths, string Template = "{name}", string? Find = null, string Replace = "", bool IsRegex = false, bool MatchCase = false, NameCase Case = NameCase.Keep,
        string? Extension = null, int Start = 1, int Step = 1);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/tools/rename/preview", HandleAsync)
        .WithName("previewRenames").WithSummary("How the names would end up, without changing them.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<List<RenameStepView>>> HandleAsync(Request request, FileExplorer explorer)
    {
        var rule = new RenameRule
        {
            Template = request.Template,
            Find = request.Find,
            Replace = request.Replace,
            IsRegex = request.IsRegex,
            MatchCase = request.MatchCase,
            Case = request.Case,
            Extension = request.Extension,
            Start = request.Start,
            Step = request.Step,
        };
        return (await explorer.Tools.PreviewRenameAsync(request.Paths, rule)).Select(s => new RenameStepView(s.Path, s.NewName, s.Problem)).ToList();
    }
}
