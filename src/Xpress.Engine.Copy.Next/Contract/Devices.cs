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
            return false;
        }
    }
}

/// <summary>
/// La marca de sesión: un fichero oculto en la raíz del dispositivo con el id de la sesión que le copia.
/// Reconoce el dispositivo con certeza si se desconecta y vuelve, y que otro dispositivo en su ruta no es
/// él. Se deja antes del primer fichero y se queda al terminar. El mismo formato que el motor viejo.
/// </summary>
internal static class SessionMarker
{
    private const string Header = "XPRESS-COPY-SESSION";

    public static string PathIn(string root) => Path.Combine(root, Paths.SessionMarker);

    public static void Write(string root, Guid session, Platforms.IDiskFiles disk)
    {
        var path = PathIn(root);
        if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
        File.WriteAllText(path, $"{Header}\n{session:D}\n");
        disk.Hide(path);
    }

    /// <summary>Cuándo se escribió la marca (la fecha del fichero), o null si no hay. Nunca lanza.</summary>
    public static DateTimeOffset? WrittenAt(string root)
    {
        try
        {
            var path = PathIn(root);
            return File.Exists(path) ? new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Lee la marca. <c>Read</c> es false si el dispositivo no dejó leer (ocupado, desconectándose): no
    /// es lo mismo que no tener marca. Nunca lanza.
    /// </summary>
    public static (bool Read, Guid? Session) Look(string root)
    {
        try
        {
            var path = PathIn(root);
            if (!File.Exists(path)) return (true, null);
            var lines = File.ReadAllLines(path);
            return (true, lines.Length >= 2 && lines[0] == Header && Guid.TryParse(lines[1], out var id) ? id : null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (false, null);
        }
    }
}
