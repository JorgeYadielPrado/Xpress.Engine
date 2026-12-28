namespace Xpress.Engine.Copy;

/// <summary>
/// En qué volumen está una ruta: <c>D:\</c>, <c>\\servidor\recurso\</c> o el punto de montaje en macOS
/// y Linux. Es información del sistema de ficheros, no del dispositivo.
/// </summary>
internal interface IVolumes
{
    /// <summary>La raíz del volumen de una ruta completa. La de un disco que no está es donde se montaría.</summary>
    public string RootOf(string fullPath);
}

/// <summary>También los de lo que no es una carpeta: en un celular, su raíz.</summary>
internal sealed class AllVolumes(IVolumes disks) : IVolumes
{
    public string RootOf(string fullPath) => DevicePath.IsAddress(fullPath) ? DevicePath.RootOf(fullPath) : disks.RootOf(fullPath);
}

/// <summary>Los bytes de un disco: libres y en total.</summary>
internal readonly record struct DiskSpace(long Free, long Total);
