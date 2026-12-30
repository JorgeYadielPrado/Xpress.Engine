using Xpress.Engine.Copy;
using Xpress.Engine.Explorer;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Computers;

/// <summary>Un disco de otro equipo como un aparato del explorador: se pega desde él y no se cambia nada en él.</summary>
internal sealed class ComputerFiles(string root, string disk, ComputerLink link) : IFileDevice, IFileEditor
{
    public DeviceTraits Traits { get; } = new() { LetsRead = false, MovesAcrossFolders = false };

    public bool IsHere() => link.Look(disk) is not null;

    public IReadOnlyList<Item>? List(string folder) =>
        link.List(NameOf(folder)) is { } entries ? [.. entries.Where(e => GivenNames.IsName(e.Name)).Select(e => ToItem(FilePath.Join(folder, e.Name), e))] : null;

    public Item? Look(string path) => link.Look(NameOf(path)) is { } entry ? ToItem(path, entry) : null;

    public Stream Open(string path) => throw new NotSupportedException();

    public Space? Space() => null;

    public IFileEditor Editor => this;

    public TimeSpan HeldFor => TimeSpan.Zero;

    public void CreateFolder(string path) => throw new UnauthorizedAccessException();

    public void CreateFile(string path) => throw new UnauthorizedAccessException();

    public void Move(Item from, string to, bool replace) => throw new UnauthorizedAccessException();

    public void Delete(Item item) => throw new UnauthorizedAccessException();

    private string NameOf(string path) => FilePath.Below(root, path) is { Length: > 0 } inside ? $"{disk}/{inside.Replace(Path.DirectorySeparatorChar, '/')}" : disk;

    private static Item ToItem(string path, GivenEntry entry) =>
        new(path, entry.IsFolder, entry.Length, entry.LastWriteUtc ?? DateTime.MinValue, entry.IsHidden || Paths.HasDotName(path), entry.IsLink);
}
