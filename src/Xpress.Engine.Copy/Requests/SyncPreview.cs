using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.AlreadyThere;
using Xpress.Engine.Copy.Features.Planning;
using Xpress.Engine.Copy.Features.Sync;

namespace Xpress.Engine.Copy;

/// <summary>
/// La vista previa de una tirada: qué se borraría, movería y copiaría en cada destino, con las mismas reglas
/// que la de verdad. Solo lee, y no espera a las tiradas en cola: dice cómo está todo ahora.
/// </summary>
internal sealed class SyncPreview(ProbeKit kit, SourceScanner scanner, IDevices devices, bool copyEmptyFiles, Language language)
{
    public async Task<IReadOnlyList<SyncPlan>> PlanAsync(IReadOnlyList<string> paths, IReadOnlyList<TargetId> targets, CopyOptions options, CancellationToken cancel)
    {
        var views = await kit.Inbox.AskAsync(new GetSyncViews(targets)).ConfigureAwait(false);
        var sync = options.Mode != CopyMode.Copy;
        var (files, order) = await Task.Run(async () =>
        {
            ScanTarget[] scanned = [.. views.Select(v => new ScanTarget(v.Target, v.Root, options.StructureFor(v.Target)))];
            var scan = await scanner.ScanAsync(
                new ScanSources(default, 0, paths, scanned, options.OnlyFiles, options.SkipIdentical || sync, Strict: sync), null, _ => { }, cancel).ConfigureAwait(false);
            return ((IReadOnlyList<PlannedFile>)PlanningRules.Decide(scan.Files, targets, options, copyEmptyFiles),
                PlanningRules.SyncOrderFor(scan.Folders, scan.Failures.Count > 0, scanned, options));
        }, cancel).ConfigureAwait(false);
        if (!sync)
        {
            var policy = RepeatPolicy.Of(options);
            var checks = await kit.Inbox.AskAsync(new PreviewChecks(files, policy)).ConfigureAwait(false);
            using var stopped = await kit.Pause.StopAsync([.. checks.Select(c => c.Target).Distinct()]).ConfigureAwait(false);
            var there = await Task.Run(() => AlreadyThereWorker.Look(devices, checks, policy.Tolerance).ToHashSet(), cancel).ConfigureAwait(false);
            files = await kit.Inbox.AskAsync(new PreviewSift(files, policy, there)).ConfigureAwait(false);
        }
        using var listing = await kit.Pause.StopAsync(sync ? [.. views.Where(v => v.Online).Select(v => v.Target)] : []).ConfigureAwait(false);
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
        if (SyncRules.Refuses(order, view) is { } why)
        {
            return Refused(why, null);
        }

        var request = SyncRules.RequestFor(order, view, files);
        try
        {
            var (delete, move) = SyncRules.Compute(request, new SyncDisk(devices).List(request, () => { }), new SyncDisk(devices).CanMove(request));
            return new SyncPlan(view.Target, request.Scopes, delete, move, ToCopy(SyncRules.Remaining(mode, files, refused: false, move)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Refused(ReasonCode.TargetUnreadable, e.Message);
        }

        IReadOnlyList<SyncFile> ToCopy(IEnumerable<PlannedFile> planned) =>
            [.. planned.Where(f => f.Skip is null && !view.Open.Contains(f.Relative)).Select(f => new SyncFile(f.Relative, f.Source.Length))];

        SyncPlan Refused(ReasonCode code, string? detail) => new(view.Target, [], [], [], [], code, Texts.Reason(code, detail, language.Current));
    }
}
