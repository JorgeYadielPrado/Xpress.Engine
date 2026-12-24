namespace Xpress.Engine.Copy;

/// <summary>
/// Cómo se llaman los parciales (un fichero a medio escribir): <c>nombre.1a2b3c4d.xpart</c>. Es el único que lo sabe: quien quiera reconocer
/// uno, o su fichero, le pregunta.
/// </summary>
internal static class PartNames
{
    private const string _extension = ".xpart";

    /// <summary>Para listar solo los de una carpeta.</summary>
    public const string Pattern = "*" + _extension;

    /// <summary>Un parcial nuevo para <paramref name="destination"/>, propio de este intento.</summary>
    public static string For(string destination) => $"{destination}.{Guid.NewGuid().ToString("N")[..8]}{_extension}";

    /// <summary>El de un aparato que no puede tener dos intentos a la vez (un celular): siempre el mismo, y el nuevo sustituye al de antes.</summary>
    public static string Fixed(string destination) => destination + _extension;

    /// <summary>Si es un parcial, de quien sea: no se copia ni se recuerda.</summary>
    public static bool IsPart(string path) => path.EndsWith(_extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Si es un parcial con el nombre que les da el motor (nunca un <c>.xpart</c> cualquiera del usuario): se puede borrar.</summary>
    public static bool IsOurs(string path)
    {
        if (!path.EndsWith(_extension, StringComparison.Ordinal))
        {
            return false;
        }

        var tag = Path.GetExtension(path.AsSpan(0, path.Length - _extension.Length));
        return tag.Length == 9 && tag[1..].IndexOfAnyExcept("0123456789abcdef") < 0;
    }

    /// <summary>El fichero que se está escribiendo en ese parcial.</summary>
    public static string FileOf(string part) => Path.ChangeExtension(part[..^_extension.Length], null);
}
