using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Copy;
using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Computers;

/// <summary>Los otros equipos de los que se puede copiar. Cada disco suyo es un aparato más, solo para leer.</summary>
internal sealed class ComputerSources(CopyEngine engine, FileExplorer explorer, ServerTexts texts, IOptions<JsonOptions> json) : IDisposable
{
    private readonly ConcurrentDictionary<string, ComputerLink> _links = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _disks = new(StringComparer.OrdinalIgnoreCase);

    public void Connect(string id, Uri url, string? key, IReadOnlyList<string> disks)
    {
        var link = _links.GetOrAdd(id, _ => new ComputerLink(texts, json.Value.SerializerOptions));
        link.Open(url, key);
        foreach (var disk in disks)
        {
            var root = $"computer://{id}/{disk}";
            if (_disks.TryAdd(root, true))
            {
                engine.Connect(new ComputerDisk(root, disk, link));
                explorer.Connect(root, new ComputerFiles(root, disk, link), type: DeviceType.Disk);
            }
        }
    }

    public void Disconnect(string id)
    {
        if (_links.TryGetValue(id, out var link))
        {
            link.Close();
        }
    }

    public void Dispose()
    {
        foreach (var link in _links.Values)
        {
            link.Dispose();
        }
    }
}
