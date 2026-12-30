namespace Xpress.Engine.Copy.Tests;

/// <summary>Carpeta temporal real que se borra al terminar el test.</summary>
internal sealed class TempDir : IDisposable
{
    public TempDir(string? name = null)
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "xcopy-next-tests", $"{name ?? "dir"}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    /// <summary>Crea un fichero con contenido pseudoaleatorio reproducible.</summary>
    public string File(string relative, long size, int seed = 1)
    {
        var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(Path, relative));   // con las barras del sistema
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        var random = new Random(seed);
        var buffer = new byte[1024 * 1024];
        using var stream = System.IO.File.Create(full);
        for (long written = 0; written < size;)
        {
            var n = (int)Math.Min(buffer.Length, size - written);
            random.NextBytes(buffer.AsSpan(0, n));
            stream.Write(buffer, 0, n);
            written += n;
        }
        return full;
    }

    /// <summary>Uno oculto en cualquier sistema: en macOS y Linux lo oculta su punto; en Windows, su atributo.</summary>
    public string Hidden(string relative, long size)
    {
        var full = File(relative, size);
        if (OperatingSystem.IsWindows())
        {
            System.IO.File.SetAttributes(full, FileAttributes.Hidden);
        }

        return full;
    }

    public void Dispose()
    {
        for (var attempt = 0; attempt < 20 && Directory.Exists(Path); attempt++)
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(50); }
        }
    }
}

internal static class Assertions
{
    /// <summary>La marca de sesión del motor en la raíz de un destino: no es contenido copiado.</summary>
    public const string SessionMarker = ".xpress-session";
    public const string DeviceUuid = ".xpress-device";

    /// <summary>Lo que dice la marca, sin estorbar a quien la escribe. Null: no está, o la tiene abierta el motor y hay que volver a mirar.</summary>
    public static string? MarkText(string root)
    {
        try
        {
            using var mark = new StreamReader(new FileStream(System.IO.Path.Combine(root, SessionMarker), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return mark.ReadToEnd();
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Lo que hay en un destino, sin la marca (tampoco a medio escribir), con rutas relativas y '/'.</summary>
    public static List<string> Files(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => !System.IO.Path.GetFileName(f).StartsWith(SessionMarker, StringComparison.Ordinal) && !System.IO.Path.GetFileName(f).StartsWith(DeviceUuid, StringComparison.Ordinal))
            .Select(f => System.IO.Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>Cada fichero del origen está en el destino, byte a byte, y no hay nada más.</summary>
    public static void SameTree(string sourceRoot, string destinationRoot)
    {
        var source = Files(sourceRoot);
        Assert.Equal(source, Files(destinationRoot));
        foreach (var relative in source)
        {
            SameFile(System.IO.Path.Combine(sourceRoot, relative), System.IO.Path.Combine(destinationRoot, relative));
        }
    }

    public static void SameFile(string expected, string actual)
    {
        Assert.True(File.Exists(actual), $"No existe {actual}");
        Assert.Equal(File.ReadAllBytes(expected), File.ReadAllBytes(actual));
    }

    public static void NoPartials(string root) =>
        Assert.Empty(Directory.EnumerateFiles(root, "*.xpart", SearchOption.AllDirectories));
}
