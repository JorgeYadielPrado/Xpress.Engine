namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// Marca de sesión: un fichero oculto en la raíz del dispositivo con el id de la sesión que le
/// está copiando. Sirve para reconocer el dispositivo con certeza si se desconecta y vuelve, aunque
/// cambie de ruta, de puerto o de datos de identidad, o si otro dispositivo ocupa su ruta. Se queda al
/// terminar: su fecha (la del fichero) dice si aún vale (<see cref="EngineOptions.SessionMarkerValidity"/>).
/// </summary>
internal static class SessionMarker
{
    public const string FileName = ".xpress-session";
    private const string Header = "XPRESS-COPY-SESSION";

    public static string PathIn(string root) => Path.Combine(root, FileName);

    /// <summary>
    /// Si la ruta es una marca de sesión. El motor nunca la copia, ni como origen ni como destino: es
    /// del dispositivo, y copiarla a otro le daría la sesión ajena.
    /// </summary>
    public static bool IsMarker(string path) => Path.GetFileName(path).Equals(FileName, StringComparison.OrdinalIgnoreCase);

    public static void Write(string root, Guid sessionId)
    {
        var path = PathIn(root);
        if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
        File.WriteAllText(path, $"{Header}\n{sessionId:D}\n");
        // Ya en el dispositivo: si lo sacan un momento después, la marca tiene que estar (es lo que lo reconoce).
        Sync.FlushFile(path);
        if (OperatingSystem.IsWindows()) File.SetAttributes(path, FileAttributes.Hidden);
    }

    /// <summary>El id de sesión escrito en ese dispositivo, o null si no hay marca legible.</summary>
    public static Guid? Read(string root) => TryRead(root, out var session, out _) ? session : null;

    /// <summary>
    /// La lee. False si el dispositivo no dejó (ocupado, recién conectado): no se sabe si la tiene, y no es lo mismo que no
    /// tenerla. <paramref name="damaged"/>: está, pero estropeada (se sacó mientras se escribía).
    /// </summary>
    public static bool TryRead(string root, out Guid? session, out bool damaged)
    {
        (session, damaged) = (null, false);
        try
        {
            var path = PathIn(root);
            if (!File.Exists(path)) return true;
            var lines = File.ReadAllLines(path);
            if (lines.Length >= 2 && lines[0] == Header && Guid.TryParse(lines[1], out var id)) session = id;
            else damaged = true;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Cuándo se escribió la marca (la fecha del fichero), o null si no hay. Nunca lanza.</summary>
    public static DateTime? WrittenUtc(string root)
    {
        try
        {
            var path = PathIn(root);
            return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Delete(string root)
    {
        var path = PathIn(root);
        if (!File.Exists(path)) return;
        File.SetAttributes(path, FileAttributes.Normal);
        File.Delete(path);
    }
}
