using System.Globalization;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Devices;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

/// <summary>Las carpetas de red que se añadieron: cada una es un dispositivo mientras responde.</summary>
internal sealed class NetworkShares
{
    private readonly JsonStore<List<string>> _all;
    private readonly NetworkShareProvider _provider;

    public NetworkShares(CopyFolders folders, IOptions<JsonOptions> json)
    {
        _all = new(folders.Shares, json.Value.SerializerOptions, saved => saved ?? []);
        _provider = new NetworkShareProvider(() => _all.Current);
    }

    /// <summary>Las que responden. No espera a ninguna.</summary>
    public IReadOnlyList<DeviceInfo> List(CultureInfo culture)
    {
        _provider.Culture = culture;
        return _provider.List();
    }

    public IReadOnlyList<NetworkShareStatus> Status => _provider.Status();

    /// <summary>False: ya estaba.</summary>
    public async Task<bool> AddAsync(string path)
    {
        var added = false;
        await _all.ChangeAsync(all => (added = !all.Contains(path, StringComparer.OrdinalIgnoreCase)) ? [.. all, path] : all);
        return added;
    }

    /// <summary>False: no estaba.</summary>
    public async Task<bool> RemoveAsync(string path)
    {
        var removed = false;
        await _all.ChangeAsync(all => (removed = all.Contains(path, StringComparer.OrdinalIgnoreCase)) ? [.. all.Where(p => !p.Equals(path, StringComparison.OrdinalIgnoreCase))] : all);
        return removed;
    }
}
