using Xpress.Engine.Devices;
using Xpress.Engine.Explorer;
using Xpress.Engine.Explorer.Devices;
using Old = Xpress.Engine.Copy;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

/// <summary>El driver MTP de verdad, del contrato viejo, como un aparato del explorador. En el corte lo implementa él y esto se quita.</summary>
internal sealed class PhoneDevice(string root, MtpTargetDriver driver) : IFileDevice, IFileEditor
{
    public DeviceTraits Traits { get; } = new() { OneThingAtATime = true, LetsRead = false, MovesAcrossFolders = false, KeepsDate = false };

    public bool IsHere() => driver.RootExists();

    public IReadOnlyList<Item>? List(string folder) => ToItems(driver.List(Inside(folder)));

    public Glimpse Glance(string folder)
    {
        try
        {
            var seen = driver.Browse(Inside(folder));
            return new Glimpse(ToItems(seen.Entries), IsOld: seen.FromCache);
        }
        catch (Exception e) when (Old.EngineErrors.ReasonOf(e) == Old.ReasonCode.TargetBusy) { return new Glimpse(null, IsBusy: true); }
    }

    public Item? Look(string path) => driver.Entry(Inside(path)) is { } entry ? ToItem(entry) : null;

    public Stream Open(string path) => throw new NotSupportedException();

    public Space? Space() => driver.Space() is var (free, total) ? new Space(free, total) : null;

    public IFileEditor Editor => this;

    /// <summary>El driver ya insiste él.</summary>
    public TimeSpan HeldFor => TimeSpan.Zero;

    public void CreateFolder(string path) => driver.CreateFolder(Inside(path));

    public void Move(Item from, string to, bool replace) => driver.Move(Inside(from.Path), Inside(to));

    public void Delete(Item item) => driver.Delete(Inside(item.Path));

    private string Inside(string path) => FilePath.Below(root, path).Replace(Path.DirectorySeparatorChar, '/');

    private IReadOnlyList<Item>? ToItems(IReadOnlyList<Old.TargetEntry>? entries) => entries is null ? null : [.. entries.Select(ToItem)];

    private Item ToItem(Old.TargetEntry entry) => new(FilePath.Join(root, entry.Path), entry.IsFolder, entry.Length, entry.LastWriteUtc, entry.Hidden || FilePath.Name(entry.Path).StartsWith('.'));
}
