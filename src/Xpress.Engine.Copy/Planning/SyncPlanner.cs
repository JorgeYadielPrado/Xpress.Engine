namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// Calcula y hace lo que sobra o está fuera de sitio en un destino frente a lo tirado
/// (<see cref="CopyMode.Differences"/>, <see cref="CopyMode.Mirror"/>, <see cref="CopyMode.Sync"/>).
/// Solo mira dentro del alcance: la carpeta que cada carpeta tirada ocupa en el destino.
/// </summary>
internal static class SyncPlanner
{
    public sealed record Work(
        ITargetTree Tree,
        string Root,
        IReadOnlyList<string> Scopes,          // rutas completas
        IReadOnlyList<(string Path, long Length)> Delete,
        IReadOnlyList<(string From, string To, long Length)> Move,
        IReadOnlyList<SourceFile> Copy,
        IReadOnlyList<string> Expected,        // destinos de todos los ficheros tirados
        Reason? Refused);

    /// <summary>
    /// Lo que habría que hacer en un destino. <paramref name="busy"/>: rutas que otro trabajo está
    /// escribiendo (no se tocan). No cambia nada en el destino.
    /// </summary>
    public static Work Compute(ITargetTree tree, IReadOnlyList<string> paths, IReadOnlyList<SourceFile> files, string root,
        Structure structure, CopyOptions options, Func<string, string> volumeOf, Func<string, bool> busy, bool copyEmpty, Texts texts)
    {
        var scopes = new List<string>();
        foreach (var path in paths)
        {
            var full = Path.GetFullPath(path);
            if (!Directory.Exists(full)) continue;   // un fichero suelto no da alcance
            var drop = Path.TrimEndingDirectorySeparator(full);
            // Dónde iría un fichero que estuviera justo dentro de la carpeta tirada: su carpeta es el alcance.
            var probe = new SourceFile(Path.Combine(drop, "probe"), 0, default, volumeOf(drop), drop);
            var scope = Path.GetDirectoryName(StructureResolver.Relative(probe, structure, options.OnlyFiles));
            if (string.IsNullOrEmpty(scope))
                return Refuse(tree, root, texts.Reason(ReasonCode.RootScope));
            var scopeFull = TargetPaths.Combine(root, scope);
            if (!scopes.Contains(scopeFull, Planner.PathComparer)) scopes.Add(scopeFull);
        }

        var expected = new Dictionary<string, SourceFile>(Planner.PathComparer);
        foreach (var file in files)
            expected[TargetPaths.Combine(root, StructureResolver.Relative(file, structure, options.OnlyFiles))] = file;

        // Lo que sobra: está en el alcance y no es el destino de ningún fichero tirado.
        // El disco puede listar el nombre de otra forma que el origen (macOS da los acentos descompuestos en
        // exFAT y FAT): comparado tal cual, un fichero bueno parecería que sobra y se borraría.
        var keep = expected.Keys.ToHashSet(DeviceNameComparer.Instance);
        var extra = new List<(string Path, long Length)>();
        var written = new Dictionary<string, DateTime>(Planner.PathComparer);
        foreach (var scope in scopes)
        {
            foreach (var (path, length, date) in tree.Files(scope))
            {
                if (keep.Contains(path) || IsOwn(path) || busy(path)) continue;
                extra.Add((path, length));
                written[path] = date;
            }
        }

        // Lo que falta o cambió (la copia normal lo hará; con Diferencias no se copia nada).
        var candidates = expected.Where(e => !busy(e.Key) && (e.Value.Length > 0 || copyEmpty)).ToList();
        var stats = tree.Stat([.. candidates.Select(e => e.Key)]);
        var present = new HashSet<string>(Planner.PathComparer);
        var missing = new List<KeyValuePair<string, SourceFile>>();
        for (var i = 0; i < candidates.Count; i++)
        {
            if (stats[i] is { } stat)
            {
                present.Add(candidates[i].Key);
                if (Planner.IsIdentical(candidates[i].Value, stat, options.IdenticalTolerance)) continue;
            }
            missing.Add(candidates[i]);
        }

        var moves = new List<(string From, string To, long Length)>();
        if (options.Mode == CopyMode.Sync && tree.CanMove)
        {
            // Un fichero que falta y está en otro sitio se mueve allí en vez de copiarse. Solo si es el
            // mismo: nombre, tamaño y fecha (como «idéntico»). Con nombre y tamaño no basta: dos fotos
            // RAW sin comprimir de tarjetas distintas miden lo mismo y se llaman igual.
            var wanted = missing
                .Where(e => !present.Contains(e.Key))
                .GroupBy(e => (Name: Path.GetFileName(e.Key).ToUpperInvariant(), e.Value.Length))
                .ToDictionary(g => g.Key, g => g.Select(e => (To: e.Key, File: e.Value)).ToList());
            foreach (var (path, length) in extra.ToList())
            {
                if (!wanted.TryGetValue((Path.GetFileName(path).ToUpperInvariant(), length), out var same) || same.Count == 0) continue;
                var stat = new TargetFileStat(length, written[path]);
                var match = same.FindIndex(c => Planner.IsIdentical(c.File, stat, options.IdenticalTolerance));
                if (match < 0) continue;   // otro contenido: se copia el bueno y este se borra como sobrante
                moves.Add((path, same[match].To, length));
                same.RemoveAt(match);
                extra.Remove((path, length));
            }
            var moved = moves.Select(m => m.To).ToHashSet(Planner.PathComparer);
            missing.RemoveAll(e => moved.Contains(e.Key));
        }

        var copy = options.Mode == CopyMode.Differences ? [] : missing.Select(e => e.Value).ToList();
        return new Work(tree, root, scopes, extra, moves, copy, [.. expected.Keys], null);
    }

    public static Work Refuse(ITargetTree tree, string root, Reason reason) => new(tree, root, [], [], [], [], [], reason);

    /// <summary>Ficheros del propio engine: el .xpart de una copia a medias y la marca de sesión.</summary>
    private static bool IsOwn(string path) =>
        path.EndsWith(PartFiles.Extension, StringComparison.OrdinalIgnoreCase)
        || Planner.PathComparer.Equals(Path.GetFileName(path), SessionMarker.FileName);

    /// <summary>Mueve y borra. Devuelve lo hecho y lo que falló (ruta completa y motivo).</summary>
    public static (List<(string From, string To, long Length)> Moved, List<(string Path, long Length)> Deleted, List<(string Path, Reason Reason)> Failed)
        Apply(Work work, Texts texts)
    {
        var moved = new List<(string, string, long)>();
        var deleted = new List<(string, long)>();
        var failed = new List<(string, Reason)>();
        foreach (var (from, to, length) in work.Move)
        {
            try
            {
                work.Tree.Move(from, to);
                moved.Add((from, to, length));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add((from, texts.Reason(ReasonCode.MoveFailed, e.Message)));
            }
        }
        foreach (var (path, length) in work.Delete)
        {
            try
            {
                work.Tree.Delete(path);
                deleted.Add((path, length));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add((path, texts.Reason(ReasonCode.DeleteFailed, e.Message)));
            }
        }
        // Las carpetas que quedaron vacías dentro del alcance (el alcance se queda).
        foreach (var scope in work.Scopes) work.Tree.RemoveEmptyFolders(scope);
        return (moved, deleted, failed);
    }
}
