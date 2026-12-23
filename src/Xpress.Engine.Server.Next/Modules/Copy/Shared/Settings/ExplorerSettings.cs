using Xpress.Engine.Explorer;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;

/// <summary>Cómo se mira cada tipo de dispositivo, y si se está al tanto de lo que hacen otros programas.</summary>
internal sealed record ExplorerSettings
{
    public DiskViewSettings Disks { get; init; } = new();

    public MemoryViewSettings Memories { get; init; } = new();

    public PhoneViewSettings Phones { get; init; } = new();

    /// <summary>Enterarse de lo que cambian otros programas en las carpetas abiertas y en los destinos.</summary>
    public bool WatchOutside { get; init; } = true;

    /// <summary>Anotar en el historial lo que otros borran en los destinos.</summary>
    public bool RecordOutsideDeletes { get; init; } = true;

    /// <summary>Y lo que otros copian en ellos.</summary>
    public bool RecordOutsideCopies { get; init; } = true;

    public DeviceViews ToViews() => new() { Disk = Disks.ToView(), Memory = Memories.ToView(), Phone = Phones.ToView() };

    /// <summary>Con esas carpetas entre las que se saltan en ese tipo, o sin ellas.</summary>
    public ExplorerSettings WithSkip(DeviceType type, IReadOnlyList<string> folders, bool skip) => type switch
    {
        DeviceType.Memory => this with { Memories = Memories with { Skip = Memories.SkipWith(folders, skip) } },
        DeviceType.Phone => this with { Phones = Phones with { Skip = Phones.SkipWith(folders, skip) } },
        _ => this with { Disks = Disks with { Skip = Disks.SkipWith(folders, skip) } },
    };

    /// <summary>Lo que se puede cambiar mientras se mira.</summary>
    public Task ApplyAsync(FileExplorer explorer)
    {
        var views = ToViews();
        return Task.WhenAll(Enum.GetValues<DeviceType>().Select(type => explorer.SetViewAsync(type, views.For(type))));
    }
}
