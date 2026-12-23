using System.Collections.Concurrent;
using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Explorer.Devices;

/// <summary>Un aparato enchufado: lo que hay en él y cómo se le pregunta. Es uno, por muchos paneles que lo miren.</summary>
/// <param name="Turn">Un disco hace una cosa pesada cada vez: lo que se le pida mientras, espera su turno.</param>
internal sealed record Device(string Root, IFileDevice Files, DeviceCalls Calls, SemaphoreSlim Turn)
{
    public Task<bool> IsHereAsync() => Calls.AskAsync(Files.IsHere);

    public Task<Item?> LookAsync(string path) => Calls.AskAsync(() => Files.Look(path));

    public Task<IReadOnlyList<Item>?> ListAsync(string folder) => Calls.AskAsync(() => Files.List(folder));

    public Task EditAsync(Action<IFileEditor> change) => Calls.AskAsync(() =>
    {
        change(Files.Editor);
        return true;
    });
}

/// <summary>Los aparatos que se están usando. De una ruta contesta el suyo, siempre el mismo.</summary>
/// <param name="rootOf">La raíz del disco de una ruta.</param>
/// <param name="open">Cómo se abre el de una raíz.</param>
/// <param name="answerLimit">Cuánto se espera a que uno conteste.</param>
internal sealed class DeviceTable(Func<string, string> rootOf, Func<string, IFileDevice> open, TimeSpan answerLimit)
{
    private readonly ConcurrentDictionary<string, Device> _devices = new(Paths.Comparer);

    public Device Of(string path) => _devices.GetOrAdd(rootOf(path), root => new Device(root, open(root), new DeviceCalls(answerLimit), new SemaphoreSlim(1)));
}
