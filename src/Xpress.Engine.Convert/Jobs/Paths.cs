namespace Xpress.Engine.Convert.Jobs;

/// <summary>Si dos rutas son el mismo fichero. En Windows y macOS da igual mayúsculas que minúsculas; en Linux se toma igual, que ante la duda es no escribir encima.</summary>
internal static class Paths
{
    public static bool AreSame(string one, string other) => string.Equals(Path.GetFullPath(one), Path.GetFullPath(other), StringComparison.OrdinalIgnoreCase);
}
