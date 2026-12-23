using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;

/// <summary>Los ajustes guardados. Un fichero roto no impide arrancar: valen los de serie.</summary>
internal sealed class SettingsStore
{
    private readonly string _path;
    private readonly JsonSerializerOptions _json;
    private readonly SemaphoreSlim _turn = new(1, 1);

    public SettingsStore(CopyFolders folders, IOptions<JsonOptions> json)
    {
        (_path, _json) = (folders.Settings, json.Value.SerializerOptions);
        AtStart = Current = JsonFile.Read<CopySettings>(_path, _json) ?? new CopySettings();
    }

    public CopySettings Current { get; private set; }

    /// <summary>Los que había al arrancar.</summary>
    public CopySettings AtStart { get; }

    /// <summary>Cambia lo que venga y lo guarda. Si algo no vale, no cambia nada.</summary>
    public async Task<CopySettings> ChangeAsync(Changes<CopySettings> changes)
    {
        await _turn.WaitAsync();
        try
        {
            var changed = changes.ApplyTo(Current, _json);
            changed.Check();
            await JsonFile.WriteAsync(_path, changed, _json);
            return Current = changed;
        }
        finally { _turn.Release(); }
    }
}
