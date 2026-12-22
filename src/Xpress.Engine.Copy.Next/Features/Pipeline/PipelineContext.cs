using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>Lo que comparten los trabajadores que copian: a dónde contestan, su cadena por destino y sus ganchos.</summary>
/// <param name="Throttle">Freno de diagnóstico; null, ninguno.</param>
/// <param name="Memory">La RAM libre del sistema.</param>
/// <param name="Time">Para la única espera por sondeo: la de RAM libre.</param>
/// <param name="Devices">Si la raíz de un destino está: sin ella no se escribe (el motor nunca la crea).</param>
/// <param name="Parts">Los parciales: se aseguran y se quitan como diga el sistema.</param>
/// <param name="Meter">Cuenta lo que se escribe.</param>
/// <param name="Folders">Deja lista la carpeta de cada destino, sin parciales huérfanos.</param>
internal sealed record PipelineContext(
    IInbox Inbox,
    TargetChains Chains,
    WriteTokens Tokens,
    IIoThrottle? Throttle,
    IMemoryProbe Memory,
    TimeProvider Time,
    IoGuard Guard,
    IDeviceProbe Devices,
    PartFiles Parts,
    PartFolders Folders,
    IWriteMeter Meter,
    CancellationToken Closing)
{
    public Task BeforeReadAsync(string path, int size) => Throttle?.BeforeReadAsync(path, size) ?? Task.CompletedTask;

    /// <summary>Asegura en el disco lo escrito hasta ahora, con plazo.</summary>
    public async Task FlushAsync(TargetId target, Microsoft.Win32.SafeHandles.SafeFileHandle output)
    {
        using var asks = Meter.Asks(target);
        await Guard.RunAsync(() => Parts.Flush(output)).ConfigureAwait(false);
    }

    public Task BeforeWriteAsync(TargetId target, int size) => Throttle?.BeforeWriteAsync(target, size) ?? Task.CompletedTask;
}
