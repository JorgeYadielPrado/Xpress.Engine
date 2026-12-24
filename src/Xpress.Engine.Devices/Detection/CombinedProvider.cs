namespace Xpress.Engine.Devices;

/// <summary>Varios proveedores como uno (<see cref="DeviceProvider.Combine"/>).</summary>
internal sealed class CombinedProvider(IDeviceProvider[] providers) : IDeviceProvider
{
    public IReadOnlyList<DeviceInfo> List()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<DeviceInfo>();
        var errors = new List<Exception>();
        foreach (var provider in providers)
        {
            IReadOnlyList<DeviceInfo> devices;
            try
            {
                devices = provider.List();
            }
            catch (Exception e) { errors.Add(e); continue; }
            foreach (var device in devices)
            {
                if (!ids.Contains(device.Id) && roots.Add(Path.TrimEndingDirectorySeparator(device.Root)))
                {
                    ids.Add(device.Id);
                    result.Add(device);
                }
            }
        }
        // Si fallaron todos, que se sepa (quien revisa lo anota); si solo alguno, los demás siguen.
        return errors.Count == 0 || errors.Count < providers.Length ? result : throw new AggregateException(errors);
    }
}
