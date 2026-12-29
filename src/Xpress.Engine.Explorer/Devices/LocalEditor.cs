using Xpress.Engine.Copy;

namespace Xpress.Engine.Explorer.Devices;

/// <summary>Cambiar un volumen de este equipo. Borrar lo hace el motor, que sabe las rarezas de cada disco.</summary>
internal sealed class LocalEditor(string root, IDeviceTree tree) : IFileEditor
{
    // En Windows, quien lo tiene abierto (las miniaturas, el antivirus) lo suelta enseguida o no lo suelta. En macOS, Spotlight puede tardar.
    public TimeSpan HeldFor { get; } = TimeSpan.FromSeconds(OperatingSystem.IsWindows() ? 10 : 30);

    public void CreateFolder(string path) => Directory.CreateDirectory(path);

    public void CreateFile(string path)
    {
        if (!Path.Exists(path))
        {
            new FileStream(path, FileMode.CreateNew).Dispose();
        }
    }

    public void Move(Item from, string to, bool replace)
    {
        if (from.IsFolder)
        {
            Directory.Move(from.Path, to);
        }
        else
        {
            File.Move(from.Path, to, replace);
        }
    }

    public void Delete(Item item)
    {
        try
        {
            if (item is { IsFolder: true, IsLink: true })
            {
                Directory.Delete(item.Path);
            }
            else if (!(item.IsFolder ? tree.DeleteIfEmpty(item.Path) || !Directory.Exists(item.Path) : tree.DeleteFile(item.Path, evenReadOnly: true)))
            {
                throw Texts.Error(m => new IOException(m), TextKey.NotDeleted, Path.GetFileName(item.Path));
            }
        }
        catch (DirectoryNotFoundException) when (Directory.Exists(root))
        {
            return;   // se fue con su carpeta: otro la borró mientras
        }
    }
}
