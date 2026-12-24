using Xpress.Engine.Copy.Features.Planning;

namespace Xpress.Engine.Copy.Features.NoRoom;

/// <summary>
/// Qué cabe de lo planificado. Puro. Se corta en orden: desde el primero que no cabe, ese y los que lo
/// siguen se quedan fuera (nunca se salta un capítulo para meter otro más pequeño).
/// </summary>
internal static class NoRoomRules
{
    /// <param name="files">Lo planificado, en orden.</param>
    /// <param name="available">Lo que queda en cada destino (null: no se sabe, cabe todo).</param>
    /// <param name="isOpen">Ya va en camino hacia esa ruta: no pide sitio otra vez.</param>
    /// <param name="cut">Los destinos ya cortados en este recorrido (con lotes, el corte sigue en los siguientes).</param>
    public static IReadOnlyList<PlannedFile> Admit(
        IReadOnlyList<PlannedFile> files, Func<TargetId, long?> available, Func<TargetId, string, bool> isOpen, HashSet<TargetId> cut)
    {
        var left = files.Select(f => f.Target).Distinct().ToDictionary(t => t, available);
        if (cut.Count == 0 && left.Values.All(l => l is null))
        {
            return files;
        }

        var admitted = new List<PlannedFile>(files.Count);
        foreach (var file in files)
        {
            if (file.Skip is not null || left[file.Target] is not { } room || isOpen(file.Target, file.Relative))
            {
                admitted.Add(file);
                continue;
            }
            if (cut.Contains(file.Target) || file.Source.Length > room)
            {
                cut.Add(file.Target);
                admitted.Add(file with { Skip = ReasonCode.NoRoom });
                continue;
            }
            left[file.Target] = room - file.Source.Length;
            admitted.Add(file);
        }
        return admitted;
    }
}
