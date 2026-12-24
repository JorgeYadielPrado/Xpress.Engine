namespace Xpress.Engine.Index.Places;

/// <summary>Cómo se reconoce un disco sin escribir nada en él. No es perfecto: dos memorias iguales y sin nombre lo comparten; por eso, al volver, se lee otra vez.</summary>
internal sealed record VolumeMark(string Label, string Format, long Size)
{
    /// <summary>El de un disco; null si no contesta, o si es de red: ese se reconoce por su ruta.</summary>
    public static VolumeMark? Of(DriveInfo drive)
    {
        try
        {
            if (!drive.IsReady || drive.DriveType == DriveType.Network)
            {
                return null;
            }
            // Fuera de Windows, la etiqueta es donde está montado: vale su último trozo.
            var label = OperatingSystem.IsWindows() ? drive.VolumeLabel : Path.GetFileName(Path.TrimEndingDirectorySeparator(drive.Name));
            return new VolumeMark(label, drive.DriveFormat, drive.TotalSize);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
