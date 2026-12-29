namespace Xpress.Engine.Copy;

/// <summary>
/// Lo que se mira de un fichero para saber si es el mismo sin leerlo: su tamaño y su fecha. El único sitio que dice
/// cuándo dos lo son.
/// </summary>
internal readonly record struct Stamp(long Length, DateTime LastWriteUtc)
{
    public static Stamp Of(FileInfo file) => new(file.Length, FileDates.Of(file) ?? default);

    /// <summary>Mismo tamaño y misma fecha, con margen (FAT guarda la hora de 2 en 2 segundos).</summary>
    public bool IsSame(Stamp other, TimeSpan tolerance) =>
        Length == other.Length && (LastWriteUtc - other.LastWriteUtc).Duration() <= tolerance;
}
