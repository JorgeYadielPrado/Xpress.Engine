using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Pipeline;

/// <summary>Lo que comparten los trabajadores que copian: a dónde contestan, su cadena por destino y sus ganchos.</summary>
/// <param name="Kept">Los parciales que esperan a que su destino siga.</param>
/// <param name="Throttle">Freno de diagnóstico; null, ninguno.</param>
/// <param name="Memory">La RAM libre del sistema.</param>
/// <param name="Devices">Con quién se habla en cada ruta.</param>
/// <param name="Meter">Cuenta lo que se escribe.</param>
internal sealed record PipelineContext(
    IInbox Inbox,
    TargetChains Chains,
    WriteTokens Tokens,
    KeptParts Kept,
    IIoThrottle? Throttle,
    IMemoryProbe Memory,
    IoGuard Guard,
    IDevices Devices,
    AttemptErrors Errors,
    IWriteMeter Meter,
    CancellationToken Closing)
{
    /// <summary>
    /// Un intento falló por algo que no es de disco: es un error del motor o de quien lo usa. El intento falla igual (el motor
    /// nunca se queda esperando por él), y se deja constancia.
    /// </summary>
    public void Note(Exception e)
    {
        if (!AttemptErrors.IsExpected(e))
        {
            Chains.Track(Task.FromException(e));
        }
    }

    public Task BeforeReadAsync(string path, int size) => Throttle?.BeforeReadAsync(path, size) ?? Task.CompletedTask;

    public Task BeforeWriteAsync(TargetId target, int size) => Throttle?.BeforeWriteAsync(target, size) ?? Task.CompletedTask;
}
