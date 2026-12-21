using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Connection;

/// <summary>
/// La E/S de la conexión: mirar los destinos, vigilar uno tras un error y dejar su marca. Todo con plazo
/// (<see cref="EngineTimings.ProbeTimeout"/>): lo colgado cuenta como «no se sabe» (o «no responde») y
/// se sigue vigilando aparte (<see cref="ProbeKit.Abandoned"/>), que cerrar el motor no espera.
/// </summary>
internal sealed class ConnectionWorker(ProbeKit kit, IDeviceProbe devices)
{
    public void Register(Routes routes)
    {
        routes.Effect<WatchTargets>(watch => kit.Work.Track(WatchAsync(watch.Looks)));
        routes.Effect<CheckDevice>(check => kit.Work.Track(CheckAsync(check)));
        routes.Effect<WriteMarker>(write => kit.Work.Track(WriteMarkerAsync(write)));
        routes.Effect<CleanParts>(clean => kit.Work.Track(kit.TryAsync(() =>
        {
            foreach (var part in clean.Parts)
            {
                try { File.Delete(Path.Combine(clean.Root, part)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    System.Diagnostics.Trace.TraceWarning(e.Message);   // se queda: nunca engaña (no tiene su nombre final)
                }
            }
            return true;
        })));
    }

    private async Task WatchAsync(IReadOnlyList<TargetLook> looks)
    {
        var seen = await Task.WhenAll(looks.Select(LookAsync)).ConfigureAwait(false);
        kit.Inbox.Post(new TargetsWatched(seen));
    }

    private async Task<TargetSeen> LookAsync(TargetLook look)
    {
        var (answered, seen) = await kit.TryAsync(() => See(look)).ConfigureAwait(false);
        return answered && seen is not null ? seen : new TargetSeen(look.Target, RootAnswer.Unknown, false, null, false);
    }

    private TargetSeen See(TargetLook look)
    {
        if (!devices.RootExists(look.Root)) return new TargetSeen(look.Target, RootAnswer.Gone, false, null, false);
        var (read, marker) = look.ReadMarker ? SessionMarker.Look(look.Root) : (false, null);
        var evidence = !look.Connected && marker is null && look.Sample.Any(s => IsThere(look.Root, s.Relative, s.Length));
        return new TargetSeen(look.Target, RootAnswer.There, read, marker, evidence);
    }

    private static bool IsThere(string root, string relative, long length)
    {
        try { return new FileInfo(Path.Combine(root, relative)) is { Exists: true } file && file.Length == length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Vigila el destino durante el plazo: en cuanto deja de responder, se desconectó.</summary>
    private async Task CheckAsync(CheckDevice check)
    {
        var until = kit.Time.GetUtcNow() + kit.Timings.DeviceProbeWindow;
        while (true)
        {
            var (answered, responds) = await kit.TryAsync(() => devices.Responds(check.Root)).ConfigureAwait(false);
            if (!answered || !responds)
            {
                kit.Inbox.Post(new DeviceChecked(check.Target, Responds: false));
                return;
            }
            if (kit.Time.GetUtcNow() >= until) break;
            await Task.Delay(kit.Timings.DeviceProbeEvery, kit.Time).ConfigureAwait(false);
        }
        kit.Inbox.Post(new DeviceChecked(check.Target, Responds: true));
    }

    private async Task WriteMarkerAsync(WriteMarker write)
    {
        var (answered, written) = await kit.TryAsync(() =>
        {
            try
            {
                SessionMarker.Write(write.Root, write.Session);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }).ConfigureAwait(false);
        kit.Inbox.Post(new MarkerWritten(write.Target, answered && written));
    }
}
