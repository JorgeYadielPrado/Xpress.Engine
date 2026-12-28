using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Changes;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Copies;

/// <summary>
/// Copia cosas a unos aparatos sin que sean trabajo suyo. En cada uno, a su turno y con la escritura del motor esperando: nunca dos cosas a la vez.
/// Los distintos, a la vez.
/// </summary>
internal sealed class ApartSender(CopyEngine engine, DeviceTable devices, CopyGuard guard)
{
    private static readonly TimeSpan _tolerance = TimeSpan.FromSeconds(2);   // lo que redondea FAT32
    private static readonly TimeSpan _lookEvery = TimeSpan.FromMilliseconds(500);

    public Task SendAsync(IReadOnlyList<(Item Item, string To)> files, Apart when, Tally tally, CancellationToken cancel) =>
        Task.WhenAll(files.GroupBy(f => devices.Of(f.To)).Select(g => ToDeviceAsync(g.Key, [.. g], when, tally, cancel)));

    private async Task ToDeviceAsync(Device device, IReadOnlyList<(Item Item, string To)> files, Apart when, Tally tally, CancellationToken cancel)
    {
        var left = new Queue<(Item Item, string To)>(files);
        try
        {
            if (when == Apart.AfterWork)
            {
                await WorkEndsAsync(device, cancel).ConfigureAwait(false);
            }

            using var turn = await device.TurnAsync(cancel).ConfigureAwait(false);
            tally.Begin();
            await using var permit = await guard.AskAsync([.. files.Select(f => f.To)], cancel).ConfigureAwait(false);
            var written = 0L;
            tally.Follow(() => Task.FromResult(Interlocked.Read(ref written)));
            while (left.TryPeek(out var next))
            {
                cancel.ThrowIfCancellationRequested();
                await OneAsync(device, next.Item, next.To, bytes => Interlocked.Exchange(ref written, bytes), tally, cancel).ConfigureAwait(false);
                Interlocked.Exchange(ref written, 0);
                left.Dequeue();
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Lo de este aparato. Lo de los demás sigue.
            foreach (var (item, _) in left)
            {
                tally.Failed(item.Path, engine.Describe(e), files: 1);
            }
        }
    }

    /// <summary>En pausa también le queda trabajo: se espera. Si se va, no hay a qué esperar.</summary>
    private async Task WorkEndsAsync(Device device, CancellationToken cancel)
    {
        while ((await engine.SnapshotAsync().ConfigureAwait(false)).Targets.Where(t => FilePath.IsIn(device.Root, t.Root)).ToList() is var targets && targets.Exists(t => t.HasWork))
        {
            if (targets.Exists(t => !t.IsConnected))
            {
                throw Texts.Error(m => new IOException(m), TextKey.NotConnected);
            }

            await Task.Delay(_lookEvery, TimeProvider.System, cancel).ConfigureAwait(false);
        }
    }

    private async Task OneAsync(Device device, Item item, string to, Action<long> wrote, Tally tally, CancellationToken cancel)
    {
        if (await device.CheckAsync(to).ConfigureAwait(false) is { IsFolder: false } there && there.Length == item.Length
            && (!device.Traits.KeepsDate || (there.LastWriteUtc - item.LastWriteUtc).Duration() <= _tolerance))
        {
            tally.Gone();   // ya estaba igual
            return;
        }

        try
        {
            await engine.CopyApartAsync(item.Path, to, device.Root, wrote, cancel).ConfigureAwait(false);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException and not ReasonException { Code: ReasonCode.TargetDisconnected or ReasonCode.EngineClosed })
        {
            tally.Failed(item.Path, engine.Describe(e), files: 1);   // ese no; los demás sí
            return;
        }

        device.Arrived(item with { Path = to });
        tally.Done(item.Length);
    }
}
