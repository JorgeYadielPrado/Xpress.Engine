namespace Xpress.Engine.Copy.Next;

/// <summary>Lo que se mira en el disco de la raíz de un destino, fuera del coordinador.</summary>
internal static class TargetRoots
{
    /// <summary>La ruta completa de una raíz, que tiene que existir: el motor nunca la crea.</summary>
    public static string Existing(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var full = Path.GetFullPath(root);
        if (!Directory.Exists(full))
            throw Texts.Error(m => new DirectoryNotFoundException(m), TextKey.TargetMissing, full);
        return full;
    }

    /// <summary>Si alguno de esos ficheros está en la raíz con su tamaño: prueba de que es el mismo dispositivo.</summary>
    public static bool HasAny(string root, IReadOnlyList<(string Relative, long Length)> files) => files.Any(f =>
    {
        try { return new FileInfo(Path.Combine(root, f.Relative)) is { Exists: true } file && file.Length == f.Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    });
}
