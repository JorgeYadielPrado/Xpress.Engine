using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Copies;

/// <summary>Tira rutas a unos destinos. Vuelve al momento: la copia sigue sola.</summary>
internal sealed class StartCopy : IEndpoint
{
    /// <param name="Paths">Ficheros o carpetas.</param>
    /// <param name="Targets">Los ids de los destinos.</param>
    /// <param name="Structure">Qué carpetas se crean en el destino.</param>
    /// <param name="CustomFolder">Su nombre, con la estructura «customFolder».</param>
    /// <param name="Into">La carpeta del destino en la que se suelta; sin ella, su raíz.</param>
    /// <param name="OnlyFiles">Solo los ficheros, sin carpetas.</param>
    /// <param name="Move">Mover: qué se hace con cada origen cuando todos sus destinos lo tienen. Sin él, se copia.</param>
    internal sealed record Request(
        IReadOnlyList<string> Paths,
        IReadOnlyList<int> Targets,
        CopyMode Mode = CopyMode.Copy,
        StructureMode Structure = StructureMode.NoStructure,
        string? CustomFolder = null,
        string? Into = null,
        bool OnlyFiles = false,
        SourceRemoval? Move = null)
    {
        public CopyOptions ToOptions() => new()
        {
            Mode = Mode,
            Structure = new Structure(Structure, CustomFolder).Within(Into),
            OnlyFiles = OnlyFiles,
            Move = Move is { } removal ? new MoveOptions { Removal = removal } : null,
        };
    }

    internal sealed record Response(long Id);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/copies", HandleAsync)
        .WithName("startCopy").WithSummary("Copies or moves paths to some targets.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static async Task<Result<Response>> HandleAsync(Request request, CopyEngine engine, TargetFinder targets, RunningCopies running)
    {
        var to = await targets.FindAsync(request.Targets);
        if (!to.Ok) return to.Error;
        var copy = engine.Copy(request.Paths, to.Data, request.ToOptions());
        running.Add(copy);
        return new Response(copy.Id.Value);
    }
}
