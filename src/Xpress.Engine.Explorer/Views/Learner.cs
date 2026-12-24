using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Views;

/// <summary>
/// Lee carpetas por adelantado, para entrar en ellas al momento y saber cuánto ocupan antes. Es lo menos urgente: va de una en una, deja pasar
/// lo que haya que borrar, y mientras se copia a ese disco va despacio. Si es un celular, no le pregunta nada hasta que acabe.
/// </summary>
internal sealed class Learner(DeviceTable devices, CopyView copies, Walker walker)
{
    private static readonly TimeSpan _whileCopying = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan _whileBusy = TimeSpan.FromSeconds(1);

    /// <param name="levels">Cuántas por debajo de esa.</param>
    public Operation Start(string folder, int levels)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(levels);
        folder = FilePath.Full(folder);
        return new Operation(OperationKind.Learn, [folder], async (tally, cancel) =>
        {
            tally.Begin();
            var device = devices.Of(folder);
            if (!await device.IsHereAsync().ConfigureAwait(false))
            {
                throw Texts.Error(m => new IOException(m), TextKey.NotConnected);
            }

            var walk = new Walk(f => ReadAsync(device, f, cancel), item => !device.IsSkipped(item.Path), levels);
            await foreach (var walked in walker.WalkAsync(device, folder, walk, cancel).ConfigureAwait(false))
            {
                tally.Expect(1);
                if (walked.Why is { } why)
                {
                    tally.Failed(walked.Folder, why, files: 1);
                }
                else
                {
                    tally.Done((walked.Items ?? []).Where(i => !i.IsFolder).Sum(i => i.Length));
                }
            }
        });
    }

    /// <summary>Lo que tiene una carpeta: si ya se conoce, sin leerla; si no, cuando no moleste.</summary>
    public async Task<IReadOnlyList<Item>?> ReadAsync(Device device, string folder, CancellationToken cancel)
    {
        if (device.Memory.Find(folder) is { } known)
        {
            return known;
        }

        if (device.Traits.OneThingAtATime)
        {
            return await WhenIdleAsync(device, folder, cancel).ConfigureAwait(false);
        }

        if (await IsWritingAsync(device).ConfigureAwait(false))
        {
            await Task.Delay(_whileCopying, TimeProvider.System, cancel).ConfigureAwait(false);
        }

        using var turn = await device.TurnAsync(cancel).ConfigureAwait(false);
        return await device.ListAsync(folder).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<Item>?> WhenIdleAsync(Device device, string folder, CancellationToken cancel)
    {
        while (true)
        {
            if (!await IsWritingAsync(device).ConfigureAwait(false) && await TryReadAsync(device, folder, cancel).ConfigureAwait(false) is { FromMemory: false } read)
            {
                return read.Items;
            }

            await Task.Delay(_whileBusy, TimeProvider.System, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>Null si está ocupado.</summary>
    private static async Task<Opened?> TryReadAsync(Device device, string folder, CancellationToken cancel)
    {
        using var turn = await device.TurnAsync(cancel).ConfigureAwait(false);
        try
        {
            return await device.OpenAsync(folder).ConfigureAwait(false);
        }
        catch (BusyException) { return null; }
    }

    private async Task<bool> IsWritingAsync(Device device) => (await copies.WritingAsync().ConfigureAwait(false)).Any(root => devices.Of(root) == device);
}
