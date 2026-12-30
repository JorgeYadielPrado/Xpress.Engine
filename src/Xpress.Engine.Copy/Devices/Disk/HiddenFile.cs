using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy;

/// <summary>Un fichero de texto oculto que el motor deja en la raíz de un aparato: se escribe entero o nada, y se lee sin estorbar.</summary>
internal static class HiddenFile
{
    /// <summary>
    /// Se escribe aparte y se le da su nombre entero: el que había sirve hasta que está el nuevo, aunque saquen el aparato a la mitad.
    /// </summary>
    /// <param name="date">La que se le pone; null, la de ahora.</param>
    public static void Write(IDiskFiles system, string path, string text, DateTime? date = null)
    {
        var part = PartNames.For(path);
        try
        {
            File.WriteAllText(part, text);
            if (date is { } its)
            {
                File.SetLastWriteTimeUtc(part, its);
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

    /// <summary>Lo que dice, o null si no está. Se puede leer también mientras quien lo escribe lo asegura.</summary>
    /// <exception cref="IOException">El aparato no contesta: no se sabe si está.</exception>
    public static string? Read(string path)
    {
        if (!IsThere(path))
        {
            return null;
        }

        using var text = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return text.ReadToEnd();
    }

    /// <summary>
    /// Si está. Lanza si el aparato no contesta (se va, está volviendo): <see cref="File.Exists"/> diría que no está, y un disco con su
    /// marca pasaría por otro.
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
}
