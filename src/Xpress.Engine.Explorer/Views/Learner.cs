using Xpress.Engine.Explorer.Changes;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Views;

/// <summary>
/// Lee carpetas por adelantado, para entrar en ellas al momento y saber cuánto ocupan antes. Es lo menos urgente: va de una en una, deja pasar
/// lo que haya que borrar, y mientras se copia a ese disco va despacio.
/// </summary>
internal sealed class Learner(DeviceTable devices, CopyView copies, Walker walker)
{
    private static readonly TimeSpan WhileCopying = TimeSpan.FromMilliseconds(100);

    /// <param name="levels">Cuántas por debajo de esa.</param>
    public Operation Start(string folder, int levels)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(levels);
        folder = FilePath.Full(folder);
        return new Operation(OperationKind.Learn, [folder], async (tally, cancel) =>
        {
            tally.Begin();
            var device = devices.Of(folder);
            if (!await device.IsHereAsync().ConfigureAwait(false)) throw new IOException(Texts.Format(TextKey.NotConnected));
            var walk = new Walk(f => ReadAsync(device, f, cancel), item => !device.IsSkipped(item.Path), levels);
            await foreach (var walked in walker.WalkAsync(device, folder, walk, cancel).ConfigureAwait(false))
            {
                tally.Expect(1);
                if (walked.Why is { } why) tally.Failed(walked.Folder, why, files: 1);
                else tally.Done((walked.Items ?? []).Where(i => !i.IsFolder).Sum(i => i.Length));
            }
        });
    }

    private async Task<IReadOnlyList<Item>?> ReadAsync(Device device, string folder, CancellationToken cancel)
    {
        if (device.Memory.Find(folder) is { } known) return known;
        if ((await copies.WritingAsync().ConfigureAwait(false)).Any(root => devices.Of(root) == device)) await Task.Delay(WhileCopying, TimeProvider.System, cancel).ConfigureAwait(false);
        using var turn = await device.TurnAsync(cancel).ConfigureAwait(false);
        return await device.ListAsync(folder).ConfigureAwait(false);
    }
}
