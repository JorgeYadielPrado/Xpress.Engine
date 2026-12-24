using System.Runtime.InteropServices;
using System.Text;

namespace Xpress.Engine.Copy.Platforms.MacOS;

/// <summary>
/// Borrar en macOS. En exFAT el sistema lista los acentos descompuestos («o» + «´») y encuentra el fichero por
/// ese nombre, pero al borrar solo vale aquel con que se escribió: con el otro contesta que no existe.
/// </summary>
internal static class MacDelete
{
    private const int _notFound = 2;       // ENOENT
    private const int _notPermitted = 1;   // EPERM
    private const int _noAccess = 13;      // EACCES

    /// <summary>Primero por su nombre; por el compuesto, solo si con aquel no se borró nada y sigue ahí.</summary>
    public static bool File(string path) =>
        Unlink(path) || !Exists(path) || (Composed(path) is { } other && Unlink(other)) || !Exists(path);

    public static bool EmptyFolder(string path) =>
        Remove(path) || !Exists(path) || (Composed(path) is { } other && Remove(other)) || !Exists(path);

    // File.Delete se calla que no encontró el fichero, y aquí hay que saberlo: si el primer nombre ya borró uno,
    // el segundo podría llevarse otro que se llama igual.
    private static bool Unlink(string path)
    {
        if (unlink(path) == 0)
        {
            return true;
        }

        var error = Marshal.GetLastPInvokeError();
        if (error == _notFound)
        {
            return false;
        }

        var why = $"{Marshal.GetPInvokeErrorMessage(error)}: {path}";
        throw error is _notPermitted or _noAccess ? new UnauthorizedAccessException(why) : new IOException(why, error);
    }

    private static bool Remove(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: false);
            return true;
        }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static bool Exists(string path)
    {
        try
        {
            _ = System.IO.File.GetAttributes(path);
            return true;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            // Sin su carpeta no se sabe si está: se pudo ir el disco entero. No es «ya no está».
            var folder = Path.GetDirectoryName(path);
            return Directory.Exists(folder) ? false : throw new DirectoryNotFoundException(folder);
        }
    }

    private static string? Composed(string path)
    {
        try
        {
            var other = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileName(path).Normalize(NormalizationForm.FormC));
            return other == path ? null : other;
        }
        catch (ArgumentException) { return null; }   // no es Unicode válido
    }

    // DllImport y no LibraryImport: este pide una clase partial, y el motor no trocea clases.
    [DllImport("libc", SetLastError = true)]
    private static extern int unlink([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
}
