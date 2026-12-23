using Microsoft.AspNetCore.Http.HttpResults;
using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Features.Copies;

/// <summary>Tira rutas a unos destinos. Vuelve al momento: la copia sigue sola.</summary>
internal static class StartCopy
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

    public static void Map(RouteGroupBuilder copies) => copies.MapPost("/", HandleAsync)
        .WithName("startCopy").WithSummary("Copies or moves paths to some targets.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static async Task<Accepted<Response>> HandleAsync(Request request, CopyEngine engine, TargetFinder targets, RunningCopies running)
    {
        var copy = engine.Copy(request.Paths, await targets.FindAsync(request.Targets), request.ToOptions());
        running.Add(copy);
        return TypedResults.Accepted($"/v1/copies/{copy.Id}", new Response(copy.Id.Value));
    }
}
