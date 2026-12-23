using System.Collections.Concurrent;
using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Explorer.Devices;

/// <summary>Los aparatos que se están usando. De una ruta contesta el suyo, siempre el mismo.</summary>
/// <param name="rootOf">La raíz del disco de una ruta.</param>
/// <param name="open">Cómo se abre el de una raíz.</param>
internal sealed class DeviceTable(Func<string, string> rootOf, Func<string, IFileDevice> open, ExplorerOptions options)
{
    private readonly ConcurrentDictionary<string, Lazy<Device>> _devices = new(Paths.Comparer);

    /// <summary>Lo que la app cambia en cualquiera de ellos.</summary>
    public FolderNews News { get; } = new();

    public Device Of(string path) => _devices.GetOrAdd(FilePath.Full(rootOf(path)), root => new Lazy<Device>(() => Open(root), LazyThreadSafetyMode.PublicationOnly)).Value;

    /// <summary>De los que ya se usan, el de esa ruta: no abre ninguno ni le pregunta al sistema. Null si nadie lo ha mirado.</summary>
    public Device? InUse(string path) => All.Where(d => FilePath.IsIn(d.Root, path)).MaxBy(d => d.Root.Length);

    /// <summary>Todos los que se usan.</summary>
    public IEnumerable<Device> All => _devices.Values.Select(d => d.Value);

    private Device Open(string root)
    {
        var device = new Device(root, open(root), new DeviceCalls(options.AnswerLimit), new FolderMemory(root, options.RememberedFolders), News);
        device.SetView(options.ViewOf(root));
        return device;
    }
}
