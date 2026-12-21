using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>Lo que comparten los trabajadores que copian: a dónde contestan, su cadena por destino y sus ganchos.</summary>
/// <param name="Throttle">Freno de diagnóstico; null, ninguno.</param>
/// <param name="Memory">La RAM libre del sistema.</param>
/// <param name="Time">Para la única espera por sondeo: la de RAM libre.</param>
/// <param name="Devices">Si la raíz de un destino está: sin ella no se escribe (el motor nunca la crea).</param>
internal sealed record PipelineContext(
    IInbox Inbox,
    TargetChains Chains,
    WriteTokens Tokens,
    IIoThrottle? Throttle,
    IMemoryProbe Memory,
    TimeProvider Time,
    IoGuard Guard,
    IDeviceProbe Devices,
    CancellationToken Closing)
{
    public Task BeforeReadAsync(string path, int size) => Throttle?.BeforeReadAsync(path, size) ?? Task.CompletedTask;

    public Task BeforeWriteAsync(TargetId target, int size) => Throttle?.BeforeWriteAsync(target, size) ?? Task.CompletedTask;
}
