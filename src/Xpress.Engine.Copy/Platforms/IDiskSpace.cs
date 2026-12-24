namespace Xpress.Engine.Copy.Platforms;

/// <summary>Lo que mide y lo que le queda al disco de una ruta.</summary>
internal interface IDiskSpace
{
    /// <summary>Null si no se sabe.</summary>
    public DiskSpace? SpaceOf(string folder)
    {
        try
        {
            var drive = new DriveInfo(folder);
            return new DiskSpace(drive.AvailableFreeSpace, drive.TotalSize);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;   // un disco que se va
        }
    }
}
