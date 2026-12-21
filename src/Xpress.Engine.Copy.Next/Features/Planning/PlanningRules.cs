namespace Xpress.Engine.Copy.Next.Features.Planning;

/// <summary>Qué se hace con cada fichero en cada destino. Puro: decide con lo que el trabajador ya miró.</summary>
internal static class PlanningRules
{
    /// <summary>Destino a destino, en el orden de lo recorrido.</summary>
    public static List<PlannedFile> Decide(IReadOnlyList<ScannedFile> files, IReadOnlyList<TargetId> targets, CopyOptions options, bool copyEmptyFiles)
    {
        var planned = new List<PlannedFile>(files.Count * targets.Count);
        foreach (var target in targets)
        {
            foreach (var file in files)
            {
                var place = file.Placements.FirstOrDefault(p => p.Target == target);
                if (place is null) continue;
                planned.Add(new PlannedFile(target, file.Source, place.Relative, place.Destination, SkipReason(file.Source, place, options, copyEmptyFiles)));
            }
        }
        return planned;
    }

    private static ReasonCode? SkipReason(SourceFile source, Placement place, CopyOptions options, bool copyEmptyFiles)
    {
        if (source.Length == 0 && !copyEmptyFiles) return ReasonCode.EmptyFile;
        if (Paths.Comparer.Equals(source.FullPath, place.Destination)) return ReasonCode.SameFile;
        if (options.SkipIdentical && place.Existing is { } there && IsIdentical(source, there, options.IdenticalTolerance))
            return ReasonCode.AlreadyThere;
        return null;
    }

    /// <summary>Mismo tamaño y misma fecha, con margen (FAT guarda la hora de 2 en 2 segundos).</summary>
    public static bool IsIdentical(SourceFile source, Stamp there, TimeSpan tolerance) =>
        source.Length == there.Length && (source.LastWriteUtc - there.LastWriteUtc).Duration() <= tolerance;
}
