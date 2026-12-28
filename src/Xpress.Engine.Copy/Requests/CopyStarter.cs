using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Changes;
using Xpress.Engine.Copy.Features.Inventory;
using Xpress.Engine.Copy.Features.Jobs;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy;

/// <summary>Empieza una tirada: comprueba que lo pedido tiene sentido y la pide al coordinador.</summary>
/// <param name="recycles">Hay papelera a la que mover.</param>
internal sealed class CopyStarter(IInbox inbox, JobStarter jobs, bool recycles)
{
    public CopyJob Copy(IReadOnlyList<string> paths, IReadOnlyList<CopyTarget> targets, CopyOptions options)
    {
        var full = Check(paths, targets, options);
        options = Settled(targets, options);
        var job = jobs.Open();
        inbox.Post(new StartJob(job.Id, full, [.. targets.Select(t => t.Id)], options));
        return job;
    }

    /// <summary>Cada fichero, a su sitio ya decidido. El que va al mismo sitio en varios destinos es uno.</summary>
    public CopyJob CopyFiles(IReadOnlyList<PlacedFile> files, CopyOptions options)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (options.Mode != CopyMode.Copy)
        {
            throw Texts.Error(m => new ArgumentException(m, nameof(options)), TextKey.PlacedOnlyCopies);
        }

        List<CopyTarget> targets = [.. files.Select(f => f.Target).Distinct()];
        Check([.. files.Select(f => f.Source)], targets, options);
        var placed = files.GroupBy(f => (Source: DevicePath.Full(f.Source), To: Inside(f.Path))).Select(g =>
            new FixedFile(g.Key.Source, g.Key.To, [.. g.Select(f => f.Target.Id).Distinct()], new KnownSource(g.First().Length, g.First().LastWriteUtc, Volume: null))).ToList();
        var job = jobs.Open();
        inbox.Post(new StartFixedJob(job.Id, placed, [.. targets.Select(t => t.Id)], options));
        return job;

        static string Inside(string path) => ChangeRules.Normalize(path) ?? throw Texts.Error(m => new ArgumentException(m, nameof(files)), TextKey.PathOutsideTarget, path);
    }

    /// <summary>Lo mismo que tiene un destino en la sesión, a otros, leído del origen original.</summary>
    public async Task<CopyJob> CloneAsync(CopyTarget from, IReadOnlyList<CopyTarget> to, CopyOptions options)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        Check([from, .. to]);
        if (to.Count == 0)
        {
            throw Texts.Error(m => new ArgumentException(m, nameof(to)), TextKey.NoTargets);
        }

        if (to.Contains(from))
        {
            throw Texts.Error(m => new ArgumentException(m, nameof(to)), TextKey.CloneSourceIsTarget);
        }

        if (options.Move is not null || options.Mode != CopyMode.Copy)
        {
            throw Texts.Error(m => new ArgumentException(m, nameof(options)), TextKey.CloneOnlyCopies);
        }

        // Primero lo que va en camino: si algo llega entre las dos preguntas, sale en la segunda.
        var open = await inbox.AskAsync(new GetOpen(from.Id)).ConfigureAwait(false);
        var files = new Dictionary<string, string>(Paths.Comparer);
        foreach (var (relative, source) in await inbox.AskAsync(new GetSources(from.Id)).ConfigureAwait(false))
        {
            files[relative] = source;
        }

        foreach (var (relative, source) in open)
        {
            files[relative] = source;   // va a quedar esto
        }

        if (files.Count == 0)
        {
            throw Texts.Error(m => new InvalidOperationException(m), TextKey.CloneSourceEmpty);
        }

        var job = jobs.Open();
        var ordered = files.OrderBy(f => f.Key, NaturalOrder.Instance).Select(f => new FixedFile(f.Value, f.Key)).ToList();
        inbox.Post(new StartFixedJob(job.Id, ordered, [.. to.Select(t => t.Id)], options));
        return job;
    }

    /// <summary>
    /// La estructura de cada destino se le pregunta a la app ya, aquí: si su código falla, el error es suyo y lo ve ella. Dentro
    /// del motor dejaría la tirada sin acabar.
    /// </summary>
    public static CopyOptions Settled(IReadOnlyList<CopyTarget> targets, CopyOptions options)
    {
        if (options.StructureOf is null)
        {
            return options;
        }

        var each = targets.Select(t => t.Id).Distinct().ToDictionary(id => id, options.StructureFor);
        return options with { StructureOf = id => each.GetValueOrDefault(id) };
    }

    /// <summary>Lo pedido tiene sentido; devuelve las rutas completas.</summary>
    public List<string> Check(IReadOnlyList<string> paths, IReadOnlyList<CopyTarget> targets, CopyOptions options)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(targets);
        if (paths.Count == 0)
        {
            throw Texts.Error(m => new ArgumentException(m, nameof(paths)), TextKey.NothingToCopy);
        }

        if (targets.Count == 0)
        {
            throw Texts.Error(m => new ArgumentException(m, nameof(targets)), TextKey.NoTargets);
        }

        Check(targets);
        if (options.Move is not null && options.Mode != CopyMode.Copy)
        {
            throw Texts.Error(m => new ArgumentException(m, nameof(options)), TextKey.MoveOnlyCopies);
        }

        if (options.Move is not null && paths.Any(DevicePath.IsAddress))
        {
            throw Texts.Error(m => new ArgumentException(m, nameof(options)), TextKey.MoveNotFromPhone);
        }

        if (options.Move is { Removal: SourceRemoval.Recycle } && !recycles)
        {
            throw Texts.Error(m => new ArgumentException(m, nameof(options)), TextKey.MoveNeedsRecycleBin);
        }

        return paths.Select(p => DevicePath.Full(p)).ToList();
    }

    /// <summary>Los ids de dos motores se repiten: con un destino ajeno se copiaría a otro disco.</summary>
    private void Check(IReadOnlyList<CopyTarget> targets)
    {
        if (!targets.All(t => t.BelongsTo(inbox)))
        {
            throw Texts.Error(m => new ArgumentException(m, nameof(targets)), TextKey.UnknownTarget);
        }
    }
}
