using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Connection;

/// <summary>
/// La E/S de la conexión: mirar los destinos, vigilar uno tras un error y dejar su marca. Todo con plazo
/// (<see cref="EngineTimings.ProbeTimeout"/>): lo colgado cuenta como «no se sabe» (o «no responde») y
/// se sigue vigilando aparte (<see cref="ProbeKit.Abandoned"/>), que cerrar el motor no espera.
/// </summary>
internal sealed class ConnectionWorker(ProbeKit kit, IDeviceProbe devices)
{
    private readonly IInbox inbox = kit.Inbox;
    private readonly BackgroundWork work = kit.Work;
    private readonly BackgroundWork abandoned = kit.Abandoned;
    private readonly EngineTimings timings = kit.Timings;
    private readonly TimeProvider time = kit.Time;

    public void Register(Routes routes)
    {
        routes.Effect<WatchTargets>(watch => work.Track(WatchAsync(watch.Looks)));
        routes.Effect<CheckDevice>(check => work.Track(CheckAsync(check)));
        routes.Effect<WriteMarker>(write => work.Track(WriteMarkerAsync(write)));
        routes.Effect<CleanParts>(clean => work.Track(TimedAsync(() =>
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
        inbox.Post(new TargetsWatched(seen));
    }

    private async Task<TargetSeen> LookAsync(TargetLook look)
    {
        var (answered, seen) = await TimedAsync(() => See(look)).ConfigureAwait(false);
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
        var until = time.GetUtcNow() + timings.DeviceProbeWindow;
        while (true)
        {
            var (answered, responds) = await TimedAsync(() => devices.Responds(check.Root)).ConfigureAwait(false);
            if (!answered || !responds)
            {
                inbox.Post(new DeviceChecked(check.Target, Responds: false));
                return;
            }
            if (time.GetUtcNow() >= until) break;
            await Task.Delay(timings.DeviceProbeEvery, time).ConfigureAwait(false);
        }
        inbox.Post(new DeviceChecked(check.Target, Responds: true));
    }

    private async Task WriteMarkerAsync(WriteMarker write)
    {
        var (answered, written) = await TimedAsync(() =>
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
        inbox.Post(new MarkerWritten(write.Target, answered && written));
    }

    /// <summary>Corre una sonda con plazo; si no contesta, se abandona (y se sigue vigilando aparte).</summary>
    private async Task<(bool Answered, T? Value)> TimedAsync<T>(Func<T> probe)
    {
        var running = Task.Run(probe);
        try
        {
            return (true, await running.WaitAsync(timings.ProbeTimeout, time).ConfigureAwait(false));
        }
        catch (TimeoutException)
        {
            abandoned.Track(running);
            return (false, default);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (true, default);
        }
    }
}
