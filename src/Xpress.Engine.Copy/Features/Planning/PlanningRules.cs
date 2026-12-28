namespace Xpress.Engine.Copy.Features.Planning;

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
                if (place is null)
                {
                    continue;
                }

                planned.Add(new PlannedFile(target, file.Source, place.Relative, place.Destination, SkipReason(file.Source, place, options, copyEmptyFiles)));
            }
        }
        return planned;
    }

    private static ReasonCode? SkipReason(SourceFile source, Placement place, CopyOptions options, bool copyEmptyFiles)
    {
        if (source.Length == 0 && !copyEmptyFiles)
        {
            return ReasonCode.EmptyFile;
        }

        if (DevicePath.LineOf(source.FullPath) is { } phone && Paths.Comparer.Equals(phone, DevicePath.LineOf(place.Destination)))
        {
            return ReasonCode.SameDevice;
        }

        if (Paths.Comparer.Equals(source.FullPath, place.Destination))
        {
            return ReasonCode.SameFile;
        }

        if ((options.SkipIdentical || options.Mode != CopyMode.Copy) && place.Existing is { } there && source.Stamp.IsSame(there, options.IdenticalTolerance))
        {
            return ReasonCode.AlreadyThere;
        }

        return null;
    }

    /// <summary>
    /// Dónde se puede borrar en cada destino: donde quedaría un fichero que estuviera justo dentro de cada
    /// carpeta tirada. Un fichero suelto no da alcance. Null si la tirada solo copia.
    /// </summary>
    public static SyncOrder? SyncOrderFor(IReadOnlyList<ScannedFolder> folders, bool incomplete, IReadOnlyList<ScanTarget> targets, CopyOptions options)
    {
        if (options.Mode == CopyMode.Copy)
        {
            return null;
        }

        var scopes = targets.ToDictionary(t => t.Id, t =>
        {
            var found = folders.Select(f => Path.GetDirectoryName(
                StructureRules.Relative(t.Structure, options.OnlyFiles, f.Volume, f.Path, true, DevicePath.Join(f.Path, "x"))) ?? "").ToList();
            return found.Contains("") ? null : (IReadOnlyList<string>)[.. found.Distinct(Paths.Comparer)];
        });
        return new SyncOrder(options.Mode, options.IdenticalTolerance, incomplete, scopes, [.. folders.Select(f => f.Path)]);
    }
}
