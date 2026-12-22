namespace Xpress.Engine.Copy.Next;

/// <summary>
/// Si el dispositivo de un destino está. Con esto el motor decide que un destino se desconectó (y
/// espera sin gastar intentos) o que volvió. El motor siempre la llama con plazo: una sonda colgada no
/// lo bloquea. No sabe qué es un dispositivo: solo mira su raíz.
/// </summary>
internal interface IDeviceProbe
{
    /// <summary>¿Existe la raíz del destino? Si no, el dispositivo no está.</summary>
    bool RootExists(string root);

    /// <summary>
    /// ¿Responde? La raíz existe y se puede leer. Uno que se acaba de desconectar puede seguir
    /// «existiendo» un momento, pero ya no deja leerla.
    /// </summary>
    bool Responds(string root);

    /// <summary>Bytes libres del destino, o null si no se sabe (entonces no se corta nada por espacio).</summary>
    long? FreeSpace(string root);
}

/// <summary>La sonda de serie: el sistema de ficheros.</summary>
internal sealed class SystemDevices : IDeviceProbe
{
    public static SystemDevices Instance { get; } = new();

    private SystemDevices()
    {
    }

    public bool RootExists(string root) => Directory.Exists(root);

    public long? FreeSpace(string root)
    {
        try { return new DriveInfo(root).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;   // una carpeta de red en Windows, o un disco que se va: no se sabe
        }
    }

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
