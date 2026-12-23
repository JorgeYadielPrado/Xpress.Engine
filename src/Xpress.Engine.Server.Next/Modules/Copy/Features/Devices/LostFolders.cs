using Xpress.Engine.Copy.Next;
using Xpress.Engine.Devices;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Devices;

/// <summary>
/// Un destino que es una carpeta de un dispositivo y la borraron con él puesto: se crea otra vez y sigue. El motor no puede saber
/// que es el mismo; aquí se sabe porque el dispositivo no se fue.
/// </summary>
internal sealed class LostFolders(CopyEngine engine, ILogger<LostFolders> log)
{
    private IReadOnlyList<string> _before = [];

    public async Task RestoreAsync(IReadOnlyList<Device> devices)
    {
        var stayed = devices.Where(d => _before.Contains(d.Info.Root)).ToList();
        _before = [.. devices.Select(d => d.Info.Root)];
        foreach (var target in (await engine.SnapshotAsync()).Targets.Where(t => !t.IsConnected && DevicePaths.IsValidFolder(t.Root)))
            if (stayed.Exists(d => d.Holds(target.Root) && Directory.Exists(d.Info.Root)) && !Directory.Exists(target.Root)) await RestoreAsync(target);
    }

    private async Task RestoreAsync(TargetSnapshot target)
    {
        try
        {
            Directory.CreateDirectory(target.Root);
            await engine.Target(target.Id).ReconnectAsync(target.Root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            log.LogWarning(e, "{Root}", target.Root);   // se prueba otra vez en la vuelta siguiente
        }
    }
}
