namespace Xpress.Engine.Explorer.Devices;

/// <summary>
/// Un fichero que se va leyendo a trozos grandes. Cada trozo espera el turno del disco: dos lecturas a la vez no lo vuelven loco saltando, y lo que
/// haya que borrar no espera a que se lea entero.
/// </summary>
internal sealed class Content(Device device, DeviceCalls calls, Stream stream) : IDisposable
{
    public const int Chunk = 4 * 1024 * 1024;

    /// <summary>Llena el trozo; menos de lo que cabe es que se acabó. Si el disco no contesta lanza, y ese trozo ya no se puede volver a usar.</summary>
    public async Task<int> ReadAsync(byte[] into, CancellationToken cancel)
    {
        using var turn = await device.TurnAsync(cancel).ConfigureAwait(false);
        return await calls.AskPatientlyAsync(() => stream.ReadAtLeast(into, into.Length, throwOnEndOfStream: false)).ConfigureAwait(false);
    }

    public void Dispose() => stream.Dispose();
}
