using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;

/// <param name="AutoMount">En Linux, montar solo lo que se enchufa.</param>
/// <param name="PhonePause">Cuándo para un celular al pausarlo: ya, y queda ocupado; o al acabar el fichero, y queda libre.</param>
internal sealed record DeviceSettings(bool AutoMount = true, PauseAt PhonePause = PauseAt.Now);
