using Xpress.Engine.Copy.Features.Pipeline;

namespace Xpress.Engine.Copy;

/// <summary>
/// Copia un fichero sin que sea trabajo de ningún destino: no pasa por la cola, así que ni sale en su lista ni cuenta en nada. Llega entero o no
/// queda nada, como los demás, y cada operación tiene su plazo.
/// </summary>
internal sealed class ApartCopier(IDevices devices, IoGuard guard, EngineOptions options, TimeProvider time, CancellationToken closing)
{
    private const int _chunk = 1024 * 1024;

    /// <param name="root">La raíz de su aparato: si no está, no se crea.</param>
    /// <param name="wrote">Lo que lleva escrito, según avanza.</param>
    public async Task CopyAsync(string source, string destination, string root, Action<long> wrote, CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel, closing);
        using var from = await WhenFreeAsync(() => devices.At(source).Reader.Open(source), late => late.Dispose(), stop.Token).ConfigureAwait(false);
        var stamp = await LookAsync(from).ConfigureAwait(false);
        var to = devices.At(destination);
        try
        {
            var part = await WhenFreeAsync(() => to.Presence.RootExists(root) ? to.Writer.Start(destination, stamp.Length, WriteMode.Buffered, stamp.LastWriteUtc)
                : throw new ReasonException(ReasonCode.TargetDisconnected), late => late.Discard(), stop.Token).ConfigureAwait(false);
            await new ApartWriting(part, guard).RunAsync(from, stamp, () => LookAsync(from), wrote, stop.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not (ReasonException or OperationCanceledException) && to.Errors.Of(e) is { Code: not ReasonCode.Other } known)
        {
            throw new ReasonException(known.Code);
        }
    }

    private Task<Stamp> LookAsync(IOpenFile file) => guard.RunAsync(() => file.Look() is var seen ? new Stamp(seen.Length, seen.LastWriteUtc ?? default) : default);

    /// <summary>Un celular puede estar un momento con otra cosa (alguien lo mira): se espera, lo que se espera a un disco que no contesta.</summary>
    private async Task<T> WhenFreeAsync<T>(Func<T> open, Action<T> release, CancellationToken stop)
    {
        for (var asked = time.GetTimestamp(); ;)
        {
            stop.ThrowIfCancellationRequested();
            try
            {
                return await guard.RunAsync(open, release).ConfigureAwait(false);
            }
            catch (ReasonException e) when (e.Code == ReasonCode.DeviceBusy && time.GetElapsedTime(asked) < options.StallTimeout)
            {
                await Task.Delay(options.Timings.DeviceProbeEvery, time, stop).ConfigureAwait(false);
            }
        }
    }

    /// <summary>El parcial de uno, hasta que toma su nombre o se quita.</summary>
    private sealed class ApartWriting(IPart part, IoGuard guard)
    {
        private bool _hung;

        public async Task RunAsync(IOpenFile from, Stamp stamp, Func<Task<Stamp>> look, Action<long> wrote, CancellationToken stop)
        {
            try
            {
                await WriteAsync(from, stamp.Length, wrote, stop).ConfigureAwait(false);
                if (await look().ConfigureAwait(false) != stamp)
                {
                    throw new ReasonException(ReasonCode.SourceChanged);
                }

                stop.ThrowIfCancellationRequested();
                await OnPartAsync(guard.FinishAsync(() => part.Seal(stamp.LastWriteUtc), Discard, part.LeftToSeal)).ConfigureAwait(false);
            }
            catch when (!_hung)
            {
                await guard.RunAsync(Discard).ConfigureAwait(false);
                throw;
            }
        }

        private async Task WriteAsync(IOpenFile from, long length, Action<long> wrote, CancellationToken stop)
        {
            // Suyo y no prestado: si una operación se abandona, sigue usándolo hasta que vuelva.
            var buffer = new byte[(int)Math.Min(_chunk, length)];
            var unsecured = 0L;
            for (var offset = 0L; offset < length;)
            {
                stop.ThrowIfCancellationRequested();
                var size = (int)Math.Min(buffer.Length, length - offset);
                var got = await guard.RunAsync(from.ReadAsync(buffer.AsMemory(0, size), offset, stop).AsTask(), null, size).ConfigureAwait(false);
                if (got == 0)
                {
                    throw new ReasonException(ReasonCode.SourceChanged);   // encogió
                }

                await OnPartAsync(guard.RunAsync(part.WriteAsync(buffer.AsMemory(0, got), offset, CancellationToken.None).AsTask(), Discard, got)).ConfigureAwait(false);
                (offset, unsecured) = (offset + got, unsecured + got);
                wrote(offset);
                if (unsecured >= part.SecureEvery)
                {
                    await SecureAsync(unsecured).ConfigureAwait(false);
                    unsecured = 0;
                }
            }

            await SecureAsync(unsecured).ConfigureAwait(false);
        }

        private Task SecureAsync(long bytes) => OnPartAsync(guard.RunAsync(part.Secure, Discard, bytes));

        private void Discard() => part.Discard();

        /// <summary>Si se abandona, el parcial lo quita la propia operación al volver: mientras, no se toca.</summary>
        private async Task OnPartAsync(Task operation)
        {
            try
            {
                await operation.ConfigureAwait(false);
            }
            catch (AbandonedException)
            {
                _hung = true;
                throw;
            }
        }
    }
}
