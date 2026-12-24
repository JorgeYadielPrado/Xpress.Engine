using Xpress.Engine.Copy.Features.Planning;

namespace Xpress.Engine.Copy.Features.Sync;

/// <summary>
/// Qué sobra y qué está fuera de sitio en un destino. Puro. Solo dentro del alcance, que es la carpeta que
/// ocupa cada carpeta tirada; ante la duda, no se borra.
/// </summary>
internal static class SyncRules
{
    /// <summary>Por qué un destino no se puede tocar (null: se puede).</summary>
    public static ReasonCode? Refuses(SyncOrder order, SyncView view)
    {
        if (order.Incomplete)
        {
            return ReasonCode.SourceIncomplete;     // lo que no se vio parecería que sobra
        }

        if (!view.Online)
        {
            return ReasonCode.TargetDisconnected;
        }

        return order.Scopes.TryGetValue(view.Target, out var scopes) && scopes is not null ? null : ReasonCode.RootScope;
    }

    public static SyncRequest RequestFor(SyncOrder order, SyncView view, IEnumerable<PlannedFile> files) => new(
        view.Target, view.Root, order.Mode, order.Tolerance, order.Scopes[view.Target]!,
        [.. files.Where(f => f.Target == view.Target).Select(f => new ExpectedFile(f.Relative, f.Source.Length, f.Source.LastWriteUtc, f.Skip is null))],
        view.Open, order.Folders);

    public static (IReadOnlyList<SyncFile> Delete, IReadOnlyList<SyncMove> Move) Compute(SyncRequest request, IReadOnlyList<PresentFile> present, bool canMove = true)
    {
        // Un disco puede listar un nombre con otros acentos o mayúsculas: comparado tal cual, un fichero bueno
        // parecería que sobra y se borraría.
        var keep = request.Expected.Select(e => Paths.Fold(e.Relative)).Concat(request.Open.Select(Paths.Fold)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var there = present.Select(p => Paths.Fold(p.Relative)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var extra = present.Where(p => !keep.Contains(Paths.Fold(p.Relative))
            && !request.Protected.Any(folder => Paths.IsUnder(folder, DevicePath.Join(request.Root, p.Relative)))).ToList();
        var moves = new List<SyncMove>();
        if (request.Mode == CopyMode.Sync && canMove)
        {
            // Lo que falta y ya está en otro sitio se mueve. Solo si es el mismo: nombre, tamaño y fecha. Dos
            // fotos de tarjetas distintas pueden llamarse igual y medir lo mismo.
            var wanted = request.Expected
                .Where(e => e.CanMove && !there.Contains(Paths.Fold(e.Relative)) && !request.Open.Contains(e.Relative)
                    && request.Scopes.Any(s => Paths.IsUnder(s, e.Relative)))
                .ToLookup(e => (Path.GetFileName(Paths.Fold(e.Relative)).ToUpperInvariant(), e.Length));
            var placed = new HashSet<string>(Paths.Comparer);
            foreach (var file in extra)
            {
                var match = wanted[(Path.GetFileName(Paths.Fold(file.Relative)).ToUpperInvariant(), file.Length)]
                    .Where(e => !placed.Contains(e.Relative) && new Stamp(e.Length, e.LastWriteUtc).IsSame(new Stamp(file.Length, file.LastWriteUtc), request.Tolerance))
                    .Select(e => e.Relative).FirstOrDefault();
                if (match is null)
                {
                    continue;
                }

                placed.Add(match);
                moves.Add(new SyncMove(file.Relative, match, file.Length));
            }
        }
        var moved = moves.Select(m => m.From).ToHashSet(Paths.Comparer);
        return ([.. extra.Where(e => !moved.Contains(e.Relative)).Select(e => new SyncFile(e.Relative, e.Length))], moves);
    }

    /// <summary>Lo que queda por copiar en un destino después de borrar y mover.</summary>
    public static IEnumerable<PlannedFile> Remaining(CopyMode mode, IEnumerable<PlannedFile> files, bool refused, IReadOnlyList<SyncMove> moved)
    {
        if (refused || mode == CopyMode.Differences)
        {
            return [];
        }

        var placed = moved.Select(m => m.To).ToHashSet(Paths.Comparer);
        return files.Select(f => placed.Contains(f.Relative) ? f with { Skip = ReasonCode.MovedInPlace } : f);
    }
}
