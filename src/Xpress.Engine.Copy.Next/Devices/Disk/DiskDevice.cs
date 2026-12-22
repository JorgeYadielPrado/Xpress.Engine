using Xpress.Engine.Copy.Next.Platforms;

namespace Xpress.Engine.Copy.Next;

/// <summary>Un disco: un volumen que el sistema monta como una carpeta.</summary>
internal sealed class DiskDevice(string root, DeviceData data, DiskParts parts) : IDevice
{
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

/// <summary>Las partes de lo que el sistema monta como una carpeta. No guardan nada de un disco: valen para todos.</summary>
internal sealed class DiskParts(IDiskFiles system, IIoErrors errors, IDeviceProbe presence)
{
    public IDeviceProbe Presence { get; } = presence;
    public DiskMarker Marker { get; } = new(system);
    public DiskFiles Files { get; } = new(system);
    public DiskReader Reader { get; } = new();
    public DiskWriter Writer { get; } = new(system, errors);
    public DiskTree Tree { get; } = new(system);
    public DiskErrors Errors { get; } = new(errors);
}
