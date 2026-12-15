namespace Xpress.Engine.Host.Services;

/// <summary>
/// Lleva a los destinos activos la profundidad de indexado que dicen los ajustes: la elegida a mano
/// para el dispositivo o, si no, la de su categoría. Es idempotente: si no cambia, el engine no
/// rehace nada.
/// </summary>
internal static class IndexDepths
{
    public static void ApplyAll(CopyEngine engine, Settings settings, IEnumerable<Device> devices)
    {
        foreach (var device in devices) Apply(engine, settings, device);
    }

    public static void Apply(CopyEngine engine, Settings settings, Device device)
    {
        if (device.TargetId is not { } id) return;
        if (engine.Targets.FirstOrDefault(t => t.Id == id) is not { } target) return;
        target.Explorer.SetIndexSkip(settings.IndexSkipFor(device.Kind));
        target.Explorer.SetHideIndexSkip(settings.HideSkipFor(device.Kind));
        target.Explorer.SetVirtual(settings.VirtualFor(device.Kind));
        target.Explorer.SetIndexDepth(settings.IndexDepthFor(device.Id, device.Kind));
        target.DefaultPause = settings.PauseFor(target.Driver);
    }
}
