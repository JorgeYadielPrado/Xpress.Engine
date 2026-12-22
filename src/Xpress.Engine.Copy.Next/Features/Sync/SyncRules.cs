using System.Text;
using Xpress.Engine.Copy.Next.Features.Planning;

namespace Xpress.Engine.Copy.Next.Features.Sync;

/// <summary>
/// Qué sobra y qué está fuera de sitio en un destino. Puro. Solo dentro del alcance, que es la carpeta que
/// ocupa cada carpeta tirada; ante la duda, no se borra.
/// </summary>
internal static class SyncRules
{
    /// <summary>Por qué un destino no se puede tocar (null: se puede).</summary>
    public static ReasonCode? Refuses(SyncOrder order, SyncView view)
    {
        if (order.Incomplete) return ReasonCode.SourceIncomplete;     // lo que no se vio parecería que sobra
        if (!view.Online) return ReasonCode.TargetDisconnected;
        return order.Scopes.TryGetValue(view.Target, out var scopes) && scopes is not null ? null : ReasonCode.RootScope;
    }

    public static SyncRequest RequestFor(SyncOrder order, SyncView view, IEnumerable<PlannedFile> files) => new(
        view.Target, view.Root, order.Mode, order.Tolerance, order.Scopes[view.Target]!,
        [.. files.Where(f => f.Target == view.Target).Select(f => new ExpectedFile(f.Relative, f.Source.Length, f.Source.LastWriteUtc, f.Skip is null))],
        view.Open, order.Folders);

    public static (IReadOnlyList<SyncFile> Delete, IReadOnlyList<SyncMove> Move) Compute(SyncRequest request, IReadOnlyList<PresentFile> present)
    {
        var keep = request.Expected.Select(e => Name(e.Relative)).Concat(request.Open.Select(Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var there = present.Select(p => Name(p.Relative)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var extra = present.Where(p => !keep.Contains(Name(p.Relative))
            && !request.Protected.Any(folder => Paths.IsUnder(folder, Path.Combine(request.Root, p.Relative)))).ToList();
        var moves = new List<SyncMove>();
        if (request.Mode == CopyMode.Sync)
        {
            // Lo que falta y ya está en otro sitio se mueve. Solo si es el mismo: nombre, tamaño y fecha. Dos
            // fotos de tarjetas distintas pueden llamarse igual y medir lo mismo.
            var wanted = request.Expected
                .Where(e => e.CanMove && !there.Contains(Name(e.Relative)) && !request.Open.Contains(e.Relative)
                    && request.Scopes.Any(s => Paths.IsUnder(s, e.Relative)))
                .ToLookup(e => (Path.GetFileName(Name(e.Relative)).ToUpperInvariant(), e.Length));
            var placed = new HashSet<string>(Paths.Comparer);
            foreach (var file in extra)
            {
                var match = wanted[(Path.GetFileName(Name(file.Relative)).ToUpperInvariant(), file.Length)]
                    .Where(e => !placed.Contains(e.Relative) && (e.LastWriteUtc - file.LastWriteUtc).Duration() <= request.Tolerance)
                    .Select(e => e.Relative).FirstOrDefault();
                if (match is null) continue;
                placed.Add(match);
                moves.Add(new SyncMove(file.Relative, match, file.Length));
            }
        }
        var moved = moves.Select(m => m.From).ToHashSet(Paths.Comparer);
        return ([.. extra.Where(e => !moved.Contains(e.Relative)).Select(e => new SyncFile(e.Relative, e.Length))], moves);
    }

    /// <summary>
    /// El nombre para comparar lo tirado con lo que lista el disco. Un disco puede dar los acentos
    /// descompuestos («e» + «´») o cambiar mayúsculas: comparado tal cual, un fichero bueno parecería que
    /// sobra y se borraría.
    /// </summary>
    private static string Name(string relative)
    {
        // El BOM con el que empiezan algunos nombres lo quita macOS al listar en exFAT y FAT.
        try { return relative.Replace("\uFEFF", "", StringComparison.Ordinal).Normalize(NormalizationForm.FormC); }
        catch (ArgumentException) { return relative; }   // no es Unicode válido: tal cual
    }

    /// <summary>Lo que queda por copiar en un destino después de borrar y mover.</summary>
    public static IEnumerable<PlannedFile> Remaining(CopyMode mode, IEnumerable<PlannedFile> files, bool refused, IReadOnlyList<SyncMove> moved)
    {
        if (refused || mode == CopyMode.Differences) return [];
        var placed = moved.Select(m => m.To).ToHashSet(Paths.Comparer);
        return files.Select(f => placed.Contains(f.Relative) ? f with { Skip = ReasonCode.MovedInPlace } : f);
    }
}
