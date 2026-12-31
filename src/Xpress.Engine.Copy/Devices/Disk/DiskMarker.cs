using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy;

/// <summary>
/// La marca de sesión: un fichero oculto en la raíz del dispositivo con el id de la sesión que le copia.
/// Reconoce el dispositivo con certeza si se desconecta y vuelve, y que otro dispositivo en su ruta no es
/// él. Se deja al conectarlo y se queda al terminar. Detrás va la nota del cliente, si puso alguna: el motor no la mira.
/// Otro equipo puede escribirle la suya encima: qué aparato es lo dice <see cref="DiskUuid"/>.
/// </summary>
internal sealed class DiskMarker(IDiskFiles system) : IDeviceMarker
{
    private const string _header = "XPRESS-COPY-SESSION";

    /// <summary>Las líneas del motor: la cabecera y la sesión.</summary>
    private const int _own = 2;

    /// <summary>Entre la sesión y el alias que dejaban las versiones de antes en la misma línea. Se conserva: aún lo leen.</summary>
    private const char _between = '\t';

    private static string PathIn(string root) => Path.Combine(root, Paths.SessionMarker);

    public void Write(string root, Guid session, string? note)
    {
        var path = PathIn(root);
        // Cambiar solo la nota no rejuvenece la sesión: su fecha dice hasta cuándo se puede seguir con ella.
        DateTime? date = Look(root).Session == session ? File.GetLastWriteTimeUtc(path) : null;
        var text = HiddenFile.Read(path)?.Split('\n', _own + 1) ?? [];
        var alias = text.Length >= _own && text[1].Split(_between, 2) is [_, var its] ? _between + its : "";
        HiddenFile.Write(system, path, $"{_header}\n{session:D}{alias}\n{note ?? (text.Length > _own ? text[_own] : "")}", date);
    }

    public void Identify(string root, Guid uuid) => DiskUuid.Write(system, root, uuid);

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
    private static string NoteIn(string path) => HiddenFile.Read(path)?.Split('\n', _own + 1) is { Length: > _own } text ? text[_own] : "";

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
            var uuid = DiskUuid.Read(root);
            if (HiddenFile.Read(PathIn(root)) is not { } text)
            {
                // Desmontado, lo que falta es la raíz: no se sabe si la tiene.
                return new(Directory.Exists(root), null, Uuid: uuid);
            }

            var lines = text.ReplaceLineEndings("\n").Split('\n').Take(_own).ToList();
            var own = lines.Count == _own && lines[0] == _header ? lines[1].Split(_between, 2) : [];
            return own.Length > 0 && Guid.TryParse(own[0], out var id)
                ? new(true, id, Uuid: uuid, OldAlias: own.Length > 1 ? TargetMark.CleanAlias(own[1]) : null) : new(true, null, Damaged: true, Uuid: uuid);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(false, null);
        }
    }
}
