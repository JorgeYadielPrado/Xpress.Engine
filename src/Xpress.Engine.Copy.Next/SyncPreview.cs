using System.Globalization;
using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Planning;
using Xpress.Engine.Copy.Next.Features.AlreadyThere;
using Xpress.Engine.Copy.Next.Features.Sync;

namespace Xpress.Engine.Copy.Next;

/// <summary>
/// La vista previa de una tirada: qué se borraría, movería y copiaría en cada destino, con las mismas reglas
/// que la de verdad. Solo lee, y no espera a las tiradas en cola: dice cómo está todo ahora.
/// </summary>
internal sealed class SyncPreview(IInbox inbox, IVolumes volumes, bool copyEmptyFiles, CultureInfo culture)
{
    public async Task<IReadOnlyList<SyncPlan>> PlanAsync(IReadOnlyList<string> paths, IReadOnlyList<TargetId> targets, CopyOptions options, CancellationToken cancel)
    {
        var views = await inbox.AskAsync(new GetSyncViews(targets)).ConfigureAwait(false);
        var sync = options.Mode != CopyMode.Copy;
        var (files, order) = await Task.Run(() =>
        {
            ScanTarget[] scanned = [.. views.Select(v => new ScanTarget(v.Target, v.Root, options.StructureFor(v.Target)))];
            var scan = new SourceScanner(volumes).Scan(
                new ScanSources(default, 0, paths, scanned, options.OnlyFiles, options.SkipIdentical || sync, Strict: sync), null, _ => { }, cancel);
            return ((IReadOnlyList<PlannedFile>)PlanningRules.Decide(scan.Files, targets, options, copyEmptyFiles),
                PlanningRules.SyncOrderFor(scan.Folders, scan.Failures.Count > 0, scanned, options));
        }, cancel).ConfigureAwait(false);
        if (!sync)
        {
            var policy = RepeatPolicy.Of(options);
            var online = views.Where(v => v.Online).ToDictionary(v => v.Target, v => v.Root);
            var checks = await inbox.AskAsync(new PreviewChecks(files, policy, online)).ConfigureAwait(false);
            var there = await Task.Run(() => AlreadyThereWorker.Look(checks, policy.Tolerance).ToHashSet(), cancel).ConfigureAwait(false);
            files = await inbox.AskAsync(new PreviewSift(files, policy, there)).ConfigureAwait(false);
        }
        return await Task.Run<IReadOnlyList<SyncPlan>>(() =>
            [.. views.Select(v => PlanFor(v, [.. files.Where(f => f.Target == v.Target)], order, options.Mode))], cancel).ConfigureAwait(false);
    }

    private SyncPlan PlanFor(SyncView view, IReadOnlyList<PlannedFile> files, SyncOrder? order, CopyMode mode)
    {
        if (order is null)
        {
            // Copiar no borra ni mueve: nunca se rechaza por el alcance.
            return view.Online ? new SyncPlan(view.Target, [], [], [], ToCopy(files)) : Refused(ReasonCode.TargetDisconnected, null);
        }
        if (SyncRules.Refuses(order, view) is { } why) return Refused(why, null);
        var request = SyncRules.RequestFor(order, view, files);
        try
        {
            var (delete, move) = SyncRules.Compute(request, SyncDisk.List(request, () => { }));
            return new SyncPlan(view.Target, request.Scopes, delete, move, ToCopy(SyncRules.Remaining(mode, files, refused: false, move)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Refused(ReasonCode.TargetUnreadable, e.Message);
        }

        IReadOnlyList<SyncFile> ToCopy(IEnumerable<PlannedFile> planned) =>
            [.. planned.Where(f => f.Skip is null && !view.Open.Contains(f.Relative)).Select(f => new SyncFile(f.Relative, f.Source.Length))];

        SyncPlan Refused(ReasonCode code, string? detail) => new(view.Target, [], [], [], [], code, Texts.Reason(code, detail, culture));
    }
}
