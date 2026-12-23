using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;

/// <summary>Los ajustes guardados.</summary>
internal sealed class SettingsStore
{
    private readonly JsonSerializerOptions _json;
    private readonly JsonStore<CopySettings> _saved;

    public SettingsStore(CopyFolders folders, IOptions<JsonOptions> json)
    {
        _json = json.Value.SerializerOptions;
        _saved = new(folders.Settings, _json, saved => saved ?? new CopySettings());
        AtStart = Current;
    }

    public CopySettings Current => _saved.Current;

    /// <summary>Los que había al arrancar.</summary>
    public CopySettings AtStart { get; }

    public Task<CopySettings> ChangeAsync(Changes<CopySettings> changes) => ChangeAsync(now => changes.ApplyTo(now, _json));

    /// <summary>Si algo no vale, no cambia nada.</summary>
    public Task<CopySettings> ChangeAsync(Func<CopySettings, CopySettings> change) => _saved.ChangeAsync(now =>
    {
        var changed = change(now);
        changed.Check();
        return changed;
    });
}
