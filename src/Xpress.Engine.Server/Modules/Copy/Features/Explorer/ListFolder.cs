using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Modules.Copy.Shared.Explorer;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Explorer;

/// <summary>Lo que hay en una carpeta y lo que va a llegar a ella.</summary>
internal sealed class ListFolder : IEndpoint
{
    /// <param name="Parent">La carpeta que la contiene; no viene en la raíz.</param>
    /// <param name="Entries">Primero las carpetas.</param>
    /// <param name="SkippedCount">Las carpetas que hay y no se enseñan.</param>
    /// <param name="FromMemory">Es lo que se sabía, sin mirar el disco.</param>
    /// <param name="LooksDamaged">El disco parece dañado: en esta carpeta, o en otra de él, se vio algo que solo pasa así.</param>
    internal sealed record Response(string Folder, string? Parent, IReadOnlyList<EntryView> Entries, long? FreeBytes, long? TotalBytes, int SkippedCount, bool FromMemory, bool LooksDamaged);

    /// <param name="Path">Su ruta completa.</param>
    /// <param name="Hidden">También lo oculto y lo del sistema.</param>
    /// <param name="Skipped">También las carpetas que se saltan.</param>
    /// <param name="Filter">Unas palabras, o un patrón («*.mkv; *.avi | *muestra*», menos lo de detrás de la barra).</param>
    /// <param name="Remembered">Solo lo que se sabe, al momento: para enseñar algo mientras se lee.</param>
    internal sealed record Query(string Path, Choice<SortBy> Sort = default, bool Descending = false, bool Hidden = false, bool Skipped = false, string? Filter = null, bool Remembered = false);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/explorer/list", HandleAsync)
        .WithName("listFolder").WithSummary("What a folder has, and what is about to arrive to it.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<Response>> HandleAsync([AsParameters] Query query, FileExplorer explorer, CopyErrors errors)
    {
        var options = new ViewOptions { Sort = query.Sort, Descending = query.Descending, Hidden = query.Hidden, Skipped = query.Skipped, Filter = query.Filter };
        var seen = query.Remembered ? await explorer.RememberedAsync(query.Path, options) : await explorer.ListAsync(query.Path, options);
        if (seen is null)
        {
            return errors.FolderNotRemembered;
        }

        return new Response(seen.Folder, explorer.ParentOf(seen.Folder), EntryView.Of(seen.Entries), seen.Space?.Free, seen.Space?.Total, seen.SkippedCount, seen.FromMemory, seen.LooksDamaged);
    }
}
