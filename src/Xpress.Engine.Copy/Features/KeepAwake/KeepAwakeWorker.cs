using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.KeepAwake;

/// <summary>Se lo pide al sistema, de una en una y en orden. Si no se puede, se copia igual.</summary>
internal sealed class KeepAwakeWorker(BackgroundWork work, IKeepAwake system, Language language)
{
    private Task _last = Task.CompletedTask;
    private IDisposable? _held;

    public void Register(Routes routes) => routes.Effect<StayAwake>(stay => work.Track(_last = SetAsync(_last, stay.On)));

    /// <summary>Al cerrar el motor: ya puede dormirse.</summary>
    public Task ReleaseAsync() => _last = SetAsync(_last, on: false);

    private async Task SetAsync(Task before, bool on)
    {
        await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await Task.Yield();   // fuera del hilo del coordinador
        var held = _held;
        _held = null;
        held?.Dispose();
        if (on)
        {
            _held = system.Start(Texts.Format(TextKey.KeepAwakeReason, language.Current));
        }
    }
}
