using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Copies;

/// <summary>Lo que se tira y a dónde: lo mismo para hacerlo que para ver antes qué haría.</summary>
/// <param name="Paths">Ficheros o carpetas.</param>
/// <param name="Targets">Los ids de los destinos.</param>
/// <param name="Structure">Qué carpetas se crean en el destino.</param>
/// <param name="CustomFolder">Su nombre, con la estructura «customFolder».</param>
/// <param name="Into">La carpeta del destino en la que se suelta; sin ella, su raíz.</param>
/// <param name="OnlyFiles">Solo los ficheros, sin carpetas.</param>
/// <param name="Move">Mover: qué se hace con cada origen cuando todos sus destinos lo tienen. Sin él, se copia.</param>
internal sealed record CopyRequest(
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
