using Xpress.Engine.Devices.Platforms;

namespace Xpress.Engine.Devices;

/// <summary>Lo que mide un disco, lo que le queda y su sistema de ficheros tal como lo dice el sistema. Es el único sitio que lo pregunta.</summary>
internal readonly record struct VolumeSize(long Total, long Free, string Format)
{
    /// <summary>El del disco de una carpeta, también sin letra o de red. Null si no está listo (un lector sin tarjeta).</summary>
    public static VolumeSize? Of(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            return WindowsVolumes.Measure(folder);   // DriveInfo solo admite letras
        }

        var drive = new DriveInfo(folder);
        return drive.IsReady ? new VolumeSize(drive.TotalSize, drive.AvailableFreeSpace, drive.DriveFormat) : null;
    }
}
