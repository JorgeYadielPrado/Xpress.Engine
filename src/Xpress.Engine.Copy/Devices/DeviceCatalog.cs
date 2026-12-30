using System.Collections.Concurrent;

namespace Xpress.Engine.Copy;

/// <summary>Qué aparato hay en una ruta. Es el único que lo decide.</summary>
internal interface IDevices
{
    public IDevice At(string path);

    /// <summary>Si se va mientras se copia de él, se le espera. A una dirección con la que nadie sabe hablar, no: nada dice que vaya a volver.</summary>
    public bool ComesBack(string volume) => At(volume).Can is var can && can.ComesBack && !(can.IsFolder && DevicePath.IsAddress(volume));
}

/// <summary>
/// Los aparatos que conoce el motor: los que le dio el cliente y, donde no le dijeron nada, un disco. Lo usan los
/// trabajadores desde varios hilos.
/// </summary>
internal sealed class DeviceCatalog(DiskParts disk) : IDevices
{
    private readonly ConcurrentDictionary<string, IDevice> _known = new(Paths.Comparer);

    /// <summary>El cliente trae con qué se le habla. Sustituye al de antes: puede ser otra conexión al mismo aparato.</summary>
    public IDevice Add(ITargetDriver driver, DeviceData data)
    {
        var device = new DriverDevice(driver, data, disk.Errors);
        Add(device);
        return device;
    }

    /// <summary>Se puede leer de él, sea o no un destino. Si ya se le conoce, no cambia nada.</summary>
    public void Know(ITargetDriver driver)
    {
        var known = _known.GetValueOrDefault(DevicePath.Root(driver.Root)) as DriverDevice;
        if (known?.Speaks(driver) != true)
        {
            Add(driver, known?.Data ?? DeviceData.Unknown);
        }
    }

    /// <summary>El cliente dice qué hay ahí.</summary>
    public void Add(IDevice device) => _known[device.Root] = device;

    public IDevice At(string path)
    {
        if (!_known.IsEmpty)
        {
            foreach (var (root, device) in _known)
            {
                if (Paths.Comparer.Equals(root, path) || DevicePath.IsInside(root, path))
                {
                    return device;
                }
            }
        }

        return new DiskDevice(path, DeviceData.Unknown, disk);
    }

    /// <summary>El aparato de una raíz: el que dio el cliente, o el que digan sus datos.</summary>
    public IDevice Make(string root, DeviceData data) => At(root) is var device && device is not DiskDevice ? device
        : data.Kind == DeviceKind.Memory ? new MemoryDevice(root, data, disk) : new DiskDevice(root, data, disk);
}
