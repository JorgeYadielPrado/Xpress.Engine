using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy;

/// <summary>
/// La marca de sesión: un fichero oculto en la raíz del dispositivo con el id de la sesión que le copia.
/// Reconoce el dispositivo con certeza si se desconecta y vuelve, y que otro dispositivo en su ruta no es
/// él. Se deja al conectarlo y se queda al terminar. Junto al id va su alias, y detrás la nota del cliente, si puso alguna: el
/// motor no la mira.
/// </summary>
internal sealed class DiskMarker(IDiskFiles system) : IDeviceMarker
{
    private const string _header = "XPRESS-COPY-SESSION";

    /// <summary>Las líneas del motor: la cabecera y la sesión.</summary>
    private const int _own = 2;

    /// <summary>Entre la sesión y el alias, en la misma línea.</summary>
    private const char _between = '\t';

    private static string PathIn(string root) => Path.Combine(root, Paths.SessionMarker);

    /// <summary>
    /// Se escribe aparte y se le da su nombre entera: la que había sirve hasta que está la nueva, aunque lo saquen a la mitad.
    /// </summary>
    public void Write(string root, Guid session, string? alias, string? note)
    {
        var path = PathIn(root);
        var part = PartNames.For(path);
        try
        {
            File.WriteAllText(part, $"{_header}\n{session:D}{(alias is null ? "" : _between + alias)}\n{note ?? NoteIn(path)}");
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

    public bool IsSame(string root, string other)
    {
        var part = PartNames.For(PathIn(root));
        try
        {
            File.WriteAllBytes(part, []);
            return File.Exists(Path.Combine(other, Path.GetFileName(part)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            Remove(part);
        }
    }

    private static void Remove(string part)
    {
        try
        {
            File.Delete(part);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;   // se fue con él: es un parcial del motor, vacío y con su nombre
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

        var text = TextIn(path).Split('\n', _own + 1);
        return text.Length > _own ? text[_own] : "";
    }

    /// <summary>Se puede leer también mientras quien la escribe la asegura.</summary>
    private static string TextIn(string path)
    {
        using var text = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return text.ReadToEnd();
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

    /// <summary>
    /// Si el fichero está. Lanza si el aparato no contesta (se va, está volviendo): <see cref="File.Exists"/> diría que no está, y un
    /// disco con su marca pasaría por otro.
    /// </summary>
    private static bool IsThere(string path)
    {
        try
        {
            File.GetAttributes(path);
            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    public MarkerSeen Look(string root)
    {
        try
        {
            var path = PathIn(root);
            if (!IsThere(path))
            {
                // Desmontado, lo que falta es la raíz: no se sabe si la tiene.
                return new(Directory.Exists(root), null);
            }

            var lines = TextIn(path).ReplaceLineEndings("\n").Split('\n').Take(_own).ToList();
            var own = lines.Count == _own && lines[0] == _header ? lines[1].Split(_between, 2) : [];
            return own.Length > 0 && Guid.TryParse(own[0], out var id)
                ? new(true, id, Alias: own.Length > 1 ? TargetMark.CleanAlias(own[1]) : null) : new(true, null, Damaged: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(false, null);
        }
    }
}
