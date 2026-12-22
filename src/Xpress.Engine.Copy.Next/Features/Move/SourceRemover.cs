using Xpress.Engine.Copy.Next.Platforms;

namespace Xpress.Engine.Copy.Next.Features.Move;

/// <summary>
/// Quitar el origen de algo que se movió. Es lo único del motor que borra un fichero del usuario que no sobra:
/// ante la duda, se queda.
/// </summary>
internal sealed class SourceRemover(IDiskFiles disk, IRecycleBin? recycleBin, IIoThrottle? throttle)
{
    private static readonly TimeSpan DateTolerance = TimeSpan.FromSeconds(2);   // FAT guarda la hora de 2 en 2 segundos

    /// <summary>
    /// Todos sus destinos lo tienen completo, y se asegura en ellos. Null si se puede quitar; si no, por qué se queda.
    /// </summary>
    public ReasonCode? Check(MovedSource source)
    {
        var now = new FileInfo(source.Path);
        if (!now.Exists) return ReasonCode.SourceMissing;
        if (now.Length != source.Length || now.LastWriteTimeUtc != source.LastWriteUtc) return ReasonCode.SourceChangedBeforeRemoval;
        foreach (var destination in source.Destinations)
        {
            var there = new FileInfo(destination);
            if (!there.Exists || there.Length != source.Length || (there.LastWriteTimeUtc - source.LastWriteUtc).Duration() > DateTolerance)
                return ReasonCode.MoveIncomplete;
            if (IsSameFile(source.Path, destination)) return ReasonCode.MoveIncomplete;
        }
        // Los pequeños no se aseguran al copiarlos: un apagón tras quitar el origen lo dejaría sin copia.
        foreach (var destination in source.Destinations)
        {
            throttle?.BeforeSecure(destination);
            disk.Secure(destination);
        }
        return null;
    }

    /// <summary>
    /// El «destino» es el propio origen visto por otro camino (un enlace, otro punto de montaje): quitarlo
    /// sería perder el único. Con el origen abierto en exclusiva, abrir el mismo fichero otra vez falla.
    /// </summary>
    private static bool IsSameFile(string source, string destination)
    {
        using var only = File.OpenHandle(source, FileMode.Open, FileAccess.Read, FileShare.None);
        try
        {
            using var other = File.OpenHandle(destination, FileMode.Open, FileAccess.Read, FileShare.Read);
            return false;
        }
        catch (IOException)
        {
            return true;   // es el mismo, o no se puede ni leer: se queda
        }
    }

    /// <summary>Lo quita, y las carpetas que deje vacías. Si se queda, por qué y el mensaje del sistema.</summary>
    public (ReasonCode? Keep, string? Detail) Remove(MovedSource source, bool recycle, bool emptyFolders)
    {
        // Lo último antes de quitarlo: que siga siendo el que se comprobó.
        var now = new FileInfo(source.Path);
        if (!now.Exists || now.Length != source.Length || now.LastWriteTimeUtc != source.LastWriteUtc) return (ReasonCode.SourceChangedBeforeRemoval, null);
        if (Delete(source.Path, recycle) is { } error) return (ReasonCode.RemoveFailed, error);
        if (emptyFolders) RemoveEmptyFolders(source, recycle);
        return (null, null);
    }

    /// <summary>Quita un fichero o una carpeta vacía. Null si se pudo; si no, el mensaje del error.</summary>
    private string? Delete(string path, bool recycle)
    {
        try
        {
            if (recycle) recycleBin!.Recycle(path);
            else if (!(Directory.Exists(path) ? disk.DeleteEmptyFolder(path) : disk.DeleteFile(path))) return path;
            return null;
        }
        catch (Exception e) when (recycle || e is IOException or UnauthorizedAccessException)
        {
            return e.Message;   // la papelera es del cliente: cualquier error suyo deja el origen donde estaba
        }
    }

    /// <summary>De abajo arriba hasta la carpeta tirada, incluida. Nunca una con algo dentro ni la raíz de un volumen.</summary>
    private void RemoveEmptyFolders(MovedSource source, bool recycle)
    {
        if (source.Drop is not { } drop) return;   // se tiró un fichero suelto: su carpeta no es nuestra
        var top = Path.TrimEndingDirectorySeparator(drop);
        for (var folder = Path.GetDirectoryName(source.Path);
             folder is not null && (Paths.Comparer.Equals(folder, top) || Paths.IsUnder(top, folder));
             folder = Path.GetDirectoryName(folder))
        {
            if (Path.GetDirectoryName(folder) is null || Paths.Comparer.Equals(folder, Path.TrimEndingDirectorySeparator(source.Volume))) return;
            try
            {
                if (!Directory.Exists(folder) || Directory.EnumerateFileSystemEntries(folder).Any()) return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return;   // no se puede mirar: se queda
            }
            if (Delete(folder, recycle) is not null) return;
        }
    }
}
