using Xpress.Engine.Copy;
using Xpress.Engine.Devices;
using Xpress.Engine.Explorer;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>Un celular como un aparato del explorador. Va aquí porque ni los dispositivos saben del explorador ni él de celulares.</summary>
internal sealed class PhoneDevice(string root, MtpTargetDriver driver) : IFileDevice, IFileEditor
{
    public DeviceTraits Traits { get; } = new() { OneThingAtATime = true, LetsRead = false, MovesAcrossFolders = false, KeepsDate = false };

    public bool IsHere() => driver.RootExists();

    public IReadOnlyList<Item>? List(string folder) => ToItems(driver.List(Inside(folder)));

    public Glimpse Glance(string folder)
    {
        var seen = driver.Browse(Inside(folder));
        return new Glimpse(ToItems(seen.Entries), seen.IsOld, seen.IsBusy);
    }

    public Item? Look(string path) => driver.Entry(Inside(path)) is { } entry ? ToItem(entry) : null;

    public Stream Open(string path) => throw new NotSupportedException();

    public Space? Space() => driver.Space() is var (free, total) ? new Space(free, total) : null;

    public IFileEditor Editor => this;

    /// <summary>El driver ya insiste él.</summary>
    public TimeSpan HeldFor => TimeSpan.Zero;

    public void CreateFolder(string path) => driver.CreateFolder(Inside(path));

    public void CreateFile(string path) => throw new NotSupportedException();

    public void Move(Item from, string to, bool replace) => driver.Move(Inside(from.Path), Inside(to));

    public void Delete(Item item) => driver.Delete(Inside(item.Path));

    private string Inside(string path) => FilePath.Below(root, path).Replace(Path.DirectorySeparatorChar, '/');

    private IReadOnlyList<Item>? ToItems(IReadOnlyList<DriverEntry>? entries) => entries is null ? null : [.. entries.Select(ToItem)];

    private Item ToItem(DriverEntry entry) => new(FilePath.Join(root, entry.Path), entry.IsFolder, entry.Length, entry.LastWriteUtc ?? DateTime.MinValue, Paths.HasDotName(entry.Path));
}
