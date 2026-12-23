using System.Collections.Concurrent;
using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Explorer.Devices;

/// <summary>Un aparato enchufado: lo que hay en él y cómo se le pregunta. Es uno, por muchos paneles que lo miren.</summary>
internal sealed record Device(string Root, IFileDevice Files, DeviceCalls Calls);

/// <summary>Los aparatos que se están usando. De una ruta contesta el suyo, siempre el mismo.</summary>
/// <param name="rootOf">La raíz del disco de una ruta.</param>
/// <param name="open">Cómo se abre el de una raíz.</param>
/// <param name="answerLimit">Cuánto se espera a que uno conteste.</param>
internal sealed class DeviceTable(Func<string, string> rootOf, Func<string, IFileDevice> open, TimeSpan answerLimit)
{
    private readonly ConcurrentDictionary<string, Device> _devices = new(Paths.Comparer);

    public Device Of(string path) => _devices.GetOrAdd(rootOf(path), root => new Device(root, open(root), new DeviceCalls(answerLimit)));
}
