using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Settings;

/// <param name="RestartRequired">Hay algo cambiado que no vale hasta arrancar otra vez.</param>
internal sealed record SettingsView(CopySettings Settings, bool RestartRequired)
{
    public static SettingsView Of(SettingsStore store) => new(store.Current, store.Current.NeedsRestart(store.AtStart));
}
