using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Planning;
using Xpress.Engine.Copy.Next.Features.Sync;

namespace Xpress.Engine.Copy.Next;

/// <summary>Dónde caería una tirada, con el mismo recorrido y la misma regla de estructura que la de verdad.</summary>
internal sealed class DropPlacer(IInbox inbox, SourceScanner scanner, Language language)
{
    public async Task<IReadOnlyList<DropPlaces>> PlaceAsync(IReadOnlyList<string> paths, IReadOnlyList<CopyTarget> targets, CopyOptions options, CancellationToken cancel)
    {
        var views = (await inbox.AskAsync(new GetSyncViews([.. targets.Select(t => t.Id)])).ConfigureAwait(false)).ToDictionary(v => v.Target);
        var structures = targets.ToDictionary(t => t.Id, t => options.StructureFor(t.Id));   // una vez: puede ser código de la app
        ScanTarget[] online = [.. targets.Where(t => views[t.Id].Online).Select(t => new ScanTarget(t.Id, views[t.Id].Root, structures[t.Id]))];
        var scan = await Task.Run(() => scanner.ScanAsync(new ScanSources(default, 0, paths, online, options.OnlyFiles, LookAtTargets: false), null, _ => { }, cancel), cancel).ConfigureAwait(false);
        IReadOnlyList<(string, string)> unread = [.. scan.Failures.Select(f => (f.Path, Texts.Reason(f.Code, f.Detail, language.Current)))];
        return [.. targets.Select(t => new DropPlaces(t, online.FirstOrDefault(o => o.Id == t.Id)?.Root, structures[t.Id].Base,
            [.. scan.Files.SelectMany(f => f.Placements.Where(p => p.Target == t.Id).Select(p => new PlacedFile(f.Source.FullPath, t, p.Relative, f.Source.Length, f.Source.LastWriteUtc)))], unread))];
    }
}
