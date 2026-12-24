using System.Collections.Concurrent;
using Xpress.Engine.Copy;

namespace Xpress.Engine.Explorer.Devices;

/// <summary>Los aparatos que se están usando. De una ruta contesta el suyo, siempre el mismo.</summary>
/// <param name="rootOf">La raíz del disco de una ruta.</param>
/// <param name="open">Cómo se abre el de una raíz.</param>
internal sealed class DeviceTable(Func<string, string> rootOf, Func<string, IFileDevice> open, ExplorerOptions options)
{
    private readonly ConcurrentDictionary<string, Lazy<Device>> _devices = new(Paths.Comparer);
    private readonly ConcurrentDictionary<string, (IFileDevice Files, DeviceType Type)> _connected = new(Paths.Comparer);
    private readonly ConcurrentDictionary<string, bool> _ahead = new(Paths.Comparer);
    private DeviceViews _views = options.Views;

    /// <summary>Lo que la app cambia en cualquiera de ellos.</summary>
    public FolderNews News { get; } = new();

    /// <summary>Si se cuenta todo lo que otros cambian en esa carpeta. Lo dice quien observa; por defecto nadie.</summary>
    public Func<string, bool> IsWatched { get; set; } = _ => false;

    /// <summary>Uno que el sistema no enseña como un disco. Si ya estaba, lo cambia: volvió con otra conexión y de lo que se sabía no hay certeza.</summary>
    public void Connect(string root, IFileDevice files, DeviceType type)
    {
        root = FilePath.Full(root);
        _connected[root] = (files, type);
        _devices.TryRemove(root, out _);
        News.Tell(root);
    }

    /// <exception cref="InvalidOperationException">Es una dirección de un aparato que nadie ha conectado.</exception>
    public Device Of(string path) => _devices.GetOrAdd(RootOf(path), root => new Lazy<Device>(() => Open(root), LazyThreadSafetyMode.PublicationOnly)).Value;

    private string RootOf(string path)
    {
        if (_connected.Keys.Where(root => FilePath.IsIn(root, path)).MaxBy(root => root.Length) is { } connected)
        {
            return connected;
        }

        return DevicePath.IsAddress(path) ? throw Texts.Error(m => new InvalidOperationException(m), TextKey.NotConnected) : FilePath.Full(rootOf(path));
    }

    /// <summary>La carpeta que lo contiene. Null si es lo de más arriba: por encima de un aparato con dirección no hay carpetas.</summary>
    public string? Above(string path) => _connected.ContainsKey(path) ? null : FilePath.Parent(path);

    /// <summary>De los que ya se usan, el de esa ruta: no abre ninguno ni le pregunta al sistema. Null si nadie lo ha mirado.</summary>
    public Device? InUse(string path) => All.Where(d => FilePath.IsIn(d.Root, path)).MaxBy(d => d.Root.Length);

    /// <summary>Todos los que se usan.</summary>
    public IEnumerable<Device> All => _devices.Values.Select(d => d.Value);

    private Device Open(string root)
    {
        var (files, type) = _connected.TryGetValue(root, out var connected) ? connected : (open(root), options.TypeOf(root));
        var calls = new DeviceCalls(options.AnswerLimit, files.Traits.OneThingAtATime ? options.BusyLimit : options.AnswerLimit);
        var device = new Device(root, files, calls, new FolderMemory(root, options.RememberedFolders), News) { Type = type, IsWatched = folder => IsWatched(folder) };
        device.SetView(ViewFor(device));
        return device;
    }

    /// <summary>Cambia cómo se mira un tipo de dispositivo. Contesta los que se usan de ese tipo.</summary>
    public IReadOnlyList<Device> SetView(DeviceType type, DiskView view)
    {
        _views = _views.With(type, view);
        List<Device> changed = [.. All.Where(d => d.Type == type)];
        foreach (var device in changed)
        {
            device.SetView(ViewFor(device));
        }

        return changed;
    }

    /// <summary>Si de este en concreto se lee algo por adelantado; cuánto, lo dice su tipo. Null, también si se lee.</summary>
    public void SetAhead(Device device, bool? reads)
    {
        if (reads is { } own)
        {
            _ahead[device.Root] = own;
        }
        else
        {
            _ahead.TryRemove(device.Root, out _);
        }

        device.SetView(ViewFor(device));
    }

    private DiskView ViewFor(Device device)
    {
        var view = _views.For(device.Type);
        if (!_ahead.TryGetValue(device.Root, out var reads))
        {
            return view;
        }

        return view with { Ahead = !reads ? Ahead.Off : view.Ahead == Ahead.Off ? Ahead.Root : view.Ahead };
    }
}
