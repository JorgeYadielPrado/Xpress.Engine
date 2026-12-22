using Xpress.Engine.Copy.Next.Platforms;

namespace Xpress.Engine.Copy.Next;

/// <summary>
/// La marca de sesión: un fichero oculto en la raíz del dispositivo con el id de la sesión que le copia.
/// Reconoce el dispositivo con certeza si se desconecta y vuelve, y que otro dispositivo en su ruta no es
/// él. Se deja antes del primer fichero y se queda al terminar. El mismo formato que el motor viejo.
/// </summary>
internal sealed class DiskMarker(IDiskFiles system) : IDeviceMarker
{
    private const string Header = "XPRESS-COPY-SESSION";

    private static string PathIn(string root) => Path.Combine(root, Paths.SessionMarker);

    public void Write(string root, Guid session)
    {
        var path = PathIn(root);
        if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
        File.WriteAllText(path, $"{Header}\n{session:D}\n");
        system.Secure(path);
        system.Hide(path);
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
            if (!File.Exists(path)) return new(true, null);
            var lines = File.ReadAllLines(path);
            return lines.Length >= 2 && lines[0] == Header && Guid.TryParse(lines[1], out var id) ? new(true, id) : new(true, null, Damaged: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(false, null);
        }
    }
}
