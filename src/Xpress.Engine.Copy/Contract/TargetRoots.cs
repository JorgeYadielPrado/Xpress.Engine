namespace Xpress.Engine.Copy;

/// <summary>Lo que se mira en el aparato de un destino antes de darlo por bueno, fuera del coordinador.</summary>
internal static class TargetRoots
{
    /// <summary>La raíz completa, que tiene que existir: el motor nunca la crea.</summary>
    public static string Existing(this IDevices devices, string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var full = DevicePath.Root(root);
        if (!devices.At(full).Presence.RootExists(full))
        {
            throw Texts.Error(m => new DirectoryNotFoundException(m), TextKey.TargetMissing, full);
        }

        return full;
    }

    /// <summary>Si alguno de esos ficheros está en la raíz con su tamaño: prueba de que es el mismo aparato.</summary>
    public static bool HasAny(this IDevice device, string root, IReadOnlyList<(string Relative, long Length)> files) => files.Any(f =>
    {
        try
        {
            return device.Files.Look(DevicePath.Join(root, f.Relative))?.Length == f.Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    });
}
