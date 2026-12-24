using Xpress.Engine.Copy.Features.Planning;

namespace Xpress.Engine.Copy.Features.AlreadyThere;

/// <summary>
/// Qué se hace con lo repetido (<see cref="RepeatedFiles"/>) y con lo que cae donde ya hay otro
/// (<see cref="PathConflicts"/>). Puro. Lo que manda es dónde cae cada fichero en el destino.
/// </summary>
internal static class AlreadyThereRules
{
    /// <summary>Lo que al recorrer «ya estaba», pero en una ruta que otro tocó: hay que volver a mirarlo.</summary>
    public static IEnumerable<ThereCheck> Doubtful(IReadOnlyList<PlannedFile> files, Func<TargetId, TouchedPaths?> touched, Func<TargetId, string?> place) =>
        files.Where(f => IsDoubtful(f, touched) && place(f.Target) is not null)
            .Select(f => new ThereCheck(f.Target, f.Relative, DevicePath.Join(place(f.Target)!, f.Relative), null));

    /// <summary>De eso, lo que ya no está se copia.</summary>
    public static IReadOnlyList<PlannedFile> Recheck(IReadOnlyList<PlannedFile> files, Func<TargetId, TouchedPaths?> touched, Func<TargetId, string, bool> isThere) =>
        [.. files.Select(f => IsDoubtful(f, touched) && !isThere(f.Target, f.Relative) ? f with { Skip = null } : f)];

    private static bool IsDoubtful(PlannedFile file, Func<TargetId, TouchedPaths?> touched) =>
        file.Skip == ReasonCode.AlreadyThere && touched(file.Target)?.IsDoubtful(file.Relative) == true;

    /// <summary>
    /// Lo entregado de lo que depende alguna decisión. Solo eso se mira en el disco: si lo borraron, no cuenta.
    /// </summary>
    public static IReadOnlyList<ThereCheck> Checks(IReadOnlyList<PlannedFile> files, JobId job, RepeatPolicy policy, Func<TargetId, TargetContents?> known, Func<TargetId, string?> place)
    {
        var checks = new Dictionary<(TargetId, string), ThereCheck>();
        var asked = new HashSet<Question>();
        foreach (var file in files.Where(f => f.Skip is null))
        {
            if (known(file.Target) is not { } target || place(file.Target) is not { } root)
            {
                continue;
            }

            var at = target.At(file.Relative);
            if (IsHis(at, file, policy))
            {
                continue;
            }

            if (asked.Add(Question.Of(file, job, policy)))
            {
                foreach (var same in Same(target, file, job, policy).Where(k => k.State == KnownState.Delivered))
                {
                    Add(same.Relative, file.Source);
                }
            }

            if (at is { State: KnownState.Delivered })
            {
                Add(at.Relative, null);
            }

            void Add(string relative, SourceFile? source) =>
                checks.TryAdd((file.Target, relative), new ThereCheck(file.Target, relative, DevicePath.Join(root, relative), source));
        }
        return [.. checks.Values];
    }

    /// <param name="isThere">Si lo entregado en esa ruta sigue ahí.</param>
    /// <param name="outdated">Filas fallidas o sin sitio de un fichero que ahora sí va: salen de la lista.</param>
    public static IReadOnlyList<PlannedFile> Sift(IReadOnlyList<PlannedFile> files, JobId job, RepeatPolicy policy,
        Func<TargetId, TargetContents?> known, Func<TargetId, string, bool> isThere, List<(TargetId Target, TransferId Id)> outdated)
    {
        var sifted = new List<PlannedFile>(files.Count);
        var here = new Dictionary<TargetId, TargetContents>();   // lo de este lote que ya se decidió copiar (o ya estaba)
        var twins = new Dictionary<Question, KnownFile?>();   // lo de antes no cambia mientras se decide: se busca una vez
        var cleared = new HashSet<Question>();
        foreach (var file in files)
        {
            if (!here.TryGetValue(file.Target, out var mine))
            {
                here[file.Target] = mine = new TargetContents();
            }

            var decided = file.Skip is null ? Decide(file, job, policy, mine, known(file.Target), Twin, isThere) : file;
            sifted.Add(decided);
            if (decided.Skip is not (null or ReasonCode.AlreadyThere) || mine.At(file.Relative) is not null)
            {
                continue;
            }

            mine.Expect(new KnownFile(file.Relative, file.Source.FullPath, file.Source.Length, file.Source.LastWriteUtc, job, file.Source.Drop, KnownState.Open));
            if (known(file.Target) is { } target && cleared.Add(Question.Of(file, job, policy)))
            {
                outdated.AddRange(Same(target, file, job, policy).Where(k => k.State == KnownState.Outside).Select(k => (file.Target, k.Id)));
            }
        }
        return sifted;

        KnownFile? Twin(PlannedFile file)
        {
            var question = Question.Of(file, job, policy);
            if (!twins.TryGetValue(question, out var twin))
            {
                twins[question] = twin = known(file.Target) is not { } target ? null : Same(target, file, job, policy)
                    .FirstOrDefault(k => k.State == KnownState.Open || (k.State == KnownState.Delivered && isThere(file.Target, k.Relative)));
            }

            return twin;
        }
    }

    private static PlannedFile Decide(PlannedFile file, JobId job, RepeatPolicy policy, TargetContents mine, TargetContents? known,
        Func<PlannedFile, KnownFile?> twinBefore, Func<TargetId, string, bool> isThere)
    {
        if (mine.At(file.Relative) is not null)
        {
            return file;   // en la misma tirada queda el primero
        }

        var at = known?.At(file.Relative);
        if (IsHis(at, file, policy))
        {
            return file;
        }

        if ((Same(mine, file, job, policy).FirstOrDefault() ?? twinBefore(file)) is { } twin)
        {
            return file with { Skip = ReasonCode.AlreadyOnTarget, At = twin.Relative };
        }

        if (at is null or { State: KnownState.Outside } || (at.State == KnownState.Delivered && !isThere(file.Target, at.Relative)))
        {
            return file;
        }

        var sameDrop = at.Job == job && !Paths.Comparer.Equals(at.Source, file.Source.FullPath);
        if (sameDrop || policy.Conflicts == PathConflicts.KeepFirst)
        {
            return file with { Skip = ReasonCode.PathTaken };
        }

        return file with { Replace = at.State == KnownState.Open };
    }

    /// <summary>
    /// Es el de esa ruta: si va en camino no se repite (lo ve quien encola), y si ya no está, se repone.
    /// </summary>
    private static bool IsHis(KnownFile? at, PlannedFile file, RepeatPolicy policy) =>
        at is { State: not KnownState.Outside } && at.IsSame(file.Relative, file.Source.Length, file.Source.LastWriteUtc, policy.Tolerance);

    /// <summary>Los que, según la opción, hacen que este esté repetido.</summary>
    private static IEnumerable<KnownFile> Same(TargetContents files, PlannedFile file, JobId job, RepeatPolicy policy) =>
        policy.Repeats == RepeatedFiles.CopyEveryPath ? []
            : files.Same(file.Relative, file.Source.Length, file.Source.LastWriteUtc, policy.Tolerance, Question.ThrownWith(file, job, policy));

    /// <summary>Lo que decide si un fichero está repetido: dos con la misma pregunta tienen la misma respuesta.</summary>
    private readonly record struct Question(TargetId Target, string Name, long Length, DateTime LastWriteUtc, Throw? Except)
    {
        public static Question Of(PlannedFile file, JobId job, RepeatPolicy policy) => new(file.Target, TargetContents.NameOf(file.Relative),
            file.Source.Length, file.Source.LastWriteUtc, ThrownWith(file, job, policy));

        /// <summary>Lo tirado con él no cuenta como repetido, salvo con <see cref="RepeatedFiles.SkipAlways"/>.</summary>
        public static Throw? ThrownWith(PlannedFile file, JobId job, RepeatPolicy policy) =>
            policy.Repeats == RepeatedFiles.SkipAlways ? null : new Throw(job, file.Source.Drop ?? file.Source.FullPath);
    }
}
