using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy;

/// <summary>Lo que el sistema monta como una carpeta. Se le habla siempre igual; cada uno dice cómo se copia en él.</summary>
internal abstract class MountedDevice(string root, DeviceData data, DiskParts parts) : IDevice
{
    public abstract ReadMode Read { get; }

    public DeviceAbilities Can => DeviceAbilities.All;
    public DeviceData Data { get; } = data;
    public string Root { get; private set; } = root;
    public IDeviceProbe Presence => parts.Presence;
    public IDeviceMarker Marker => parts.Marker;
    public IDeviceFiles Files => parts.Files;
    public IDeviceReader Reader => parts.Reader;
    public IDeviceWriter Writer => parts.Writer;
    public IDeviceTree Tree => parts.Tree;
    public IDeviceErrors Errors => parts.Errors;

    public void IsNowAt(string root) => Root = root;
}

/// <summary>Un disco, interno o externo, o un recurso de red, que se comporta igual: comparte la lectura con los demás.</summary>
internal sealed class DiskDevice(string root, DeviceData data, DiskParts parts) : MountedDevice(root, data, parts)
{
    public override ReadMode Read => ReadMode.Shared;
}

/// <summary>
/// Una memoria USB o una tarjeta: copia por su cuenta, porque es lenta y así no frena a nadie. Su formato (FAT32, exFAT,
/// NTFS…) es del volumen, no la hace ser memoria.
/// </summary>
internal sealed class MemoryDevice(string root, DeviceData data, DiskParts parts) : MountedDevice(root, data, parts)
{
    public override ReadMode Read => ReadMode.Isolated;
}

/// <summary>Las partes de lo que el sistema monta como una carpeta. No guardan nada de un disco: valen para todos.</summary>
internal sealed class DiskParts
{
    public DiskParts(IDiskFiles system, IIoErrors errors, IDeviceProbe presence)
    {
        Presence = presence;
        Marker = new DiskMarker(system);
        Files = new DiskFiles(system);
        Tree = new DiskTree(system);
        Reader = new DiskReader(Files, Tree);
        Writer = new DiskWriter(system, errors);
        Errors = new DiskErrors(errors);
    }

    public IDeviceProbe Presence { get; }
    public DiskMarker Marker { get; }
    public DiskFiles Files { get; }
    public DiskReader Reader { get; }
    public DiskWriter Writer { get; }
    public DiskTree Tree { get; }
    public DiskErrors Errors { get; }
}
