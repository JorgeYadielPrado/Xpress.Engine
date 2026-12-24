using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy;

/// <summary>
/// La marca de sesión: un fichero oculto en la raíz del dispositivo con el id de la sesión que le copia.
/// Reconoce el dispositivo con certeza si se desconecta y vuelve, y que otro dispositivo en su ruta no es
/// él. Se deja antes del primer fichero y se queda al terminar. Detrás del id va la nota del cliente, si puso alguna: el
/// motor no la mira.
/// </summary>
internal sealed class DiskMarker(IDiskFiles system) : IDeviceMarker
{
    private const string _header = "XPRESS-COPY-SESSION";

    /// <summary>Las líneas del motor: la cabecera y la sesión.</summary>
    private const int _own = 2;

    private static string PathIn(string root) => Path.Combine(root, Paths.SessionMarker);

    /// <summary>
    /// Se escribe aparte y se le da su nombre entera: la que había sirve hasta que está la nueva, aunque lo saquen a la mitad.
    /// </summary>
    public void Write(string root, Guid session, string? note)
    {
        var path = PathIn(root);
        var part = PartNames.For(path);
        try
        {
            File.WriteAllText(part, $"{_header}\n{session:D}\n{note ?? NoteIn(path)}");
            // Cambiar solo la nota no rejuvenece la sesión: su fecha dice hasta cuándo se puede seguir con ella.
            if (Look(root).Session == session)
            {
                File.SetLastWriteTimeUtc(part, File.GetLastWriteTimeUtc(path));
            }

            system.Secure(part);
            system.Hide(part);
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
            }

            File.Move(part, path, overwrite: true);
            system.Secure(path);
        }
        catch
        {
            File.Delete(part);
            throw;
        }
    }

    public DeviceNote? Note(string root) =>
        Look(root) is { Session: { } session } ? new DeviceNote(session, WrittenAt(root), NoteIn(PathIn(root))) : null;

    /// <summary>Tal como se dejó, también con sus líneas.</summary>
    private static string NoteIn(string path)
    {
        if (!File.Exists(path))
        {
            return "";
        }

        var text = File.ReadAllText(path).Split('\n', _own + 1);
        return text.Length > _own ? text[_own] : "";
    }

    public DateTimeOffset? WrittenAt(string root)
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

    public MarkerSeen Look(string root)
    {
        try
        {
            var path = PathIn(root);
            if (!File.Exists(path))
            {
                return new(true, null);
            }

            var lines = File.ReadLines(path).Take(_own).ToList();
            return lines.Count == _own && lines[0] == _header && Guid.TryParse(lines[1], out var id) ? new(true, id) : new(true, null, Damaged: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(false, null);
        }
    }
}
