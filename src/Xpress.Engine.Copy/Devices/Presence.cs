using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy;

/// <summary>
/// Si el dispositivo de un destino está. Con esto el motor decide que un destino se desconectó (y
/// espera sin gastar intentos) o que volvió. El motor siempre la llama con plazo: una sonda colgada no
/// lo bloquea. No sabe qué es un dispositivo: solo mira su raíz.
/// </summary>
internal interface IDeviceProbe
{
    /// <summary>¿Existe la raíz del destino? Si no, el dispositivo no está.</summary>
    public bool RootExists(string root);

    /// <summary>
    /// ¿Responde? La raíz existe y se puede leer. Uno que se acaba de desconectar puede seguir
    /// «existiendo» un momento, pero ya no deja leerla.
    /// </summary>
    public bool Responds(string root);

    /// <summary>Bytes libres del destino, o null si no se sabe (entonces no se corta nada por espacio).</summary>
    public long? FreeSpace(string root);
}

/// <summary>La sonda de serie: el sistema de ficheros.</summary>
internal sealed class SystemDevices(IDiskSpace disks) : IDeviceProbe
{
    public bool RootExists(string root) => Directory.Exists(root);

    public long? FreeSpace(string root) => disks.SpaceOf(root)?.Free;

    public bool Responds(string root)
    {
        try
        {
            using var entries = Directory.EnumerateFileSystemEntries(root).GetEnumerator();
            _ = entries.MoveNext();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e is UnauthorizedAccessException;   // sin permiso para mirar dentro, pero está
        }
    }
}
