using System.Threading.Channels;
using Xpress.Engine.Convert.Planning;
using Xpress.Engine.Convert.Tools;

namespace Xpress.Engine.Convert.Drafts;

/// <summary>Mira lo que se prepara, unos pocos a la vez, según llega. Se le puede pedir más en cualquier momento: va detrás.</summary>
/// <param name="readers">Cuántos se miran a la vez, ahora.</param>
internal sealed class DraftReader(Analyzer analyzer, ITools tools, Func<int> readers, TimeProvider time) : IAsyncDisposable
{
    /// <summary>Lo que espera el que ahora no puede: le toca a otro, o falta FFmpeg.</summary>
    private static readonly TimeSpan _rest = TimeSpan.FromMilliseconds(500);

    private readonly Channel<string> _asked = Channel.CreateUnbounded<string>();
    private readonly CancellationTokenSource _close = new();
    private Task _working = Task.CompletedTask;

    /// <summary>Nunca espera.</summary>
    public void Ask(string source) => _asked.Writer.TryWrite(source);

    public void Start(DraftList list) => _working = Task.WhenAll(Enumerable.Range(0, ConvertSettings.MostReaders).Select(number => Task.Run(() => WorkAsync(number, list))));

    private async Task WorkAsync(int number, DraftList list)
    {
        try
        {
            while (await _asked.Reader.WaitToReadAsync(_close.Token).ConfigureAwait(false))
            {
                if (number >= readers() || !tools.AreThere)
                {
                    await Task.Delay(_rest, time, _close.Token).ConfigureAwait(false);
                }
                else if (_asked.Reader.TryRead(out var source) && list.Take(source) is { } asked)
                {
                    list.Put(asked, await LookAsync(asked.Request).ConfigureAwait(false));
                }
            }
        }
        catch (OperationCanceledException) { }   // se cierra: lo que falte se mira la próxima vez
    }

    /// <summary>Un fichero que falla, falla solo él: los demás se siguen mirando.</summary>
    private async Task<Analysis> LookAsync(ConvertRequest request)
    {
        try
        {
            return await analyzer.AnalyzeAsync(request, _close.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new Analysis(null, Problem: ConvertProblem.Unexpected, Detail: e.Message);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _close.CancelAsync().ConfigureAwait(false);
        await _working.ConfigureAwait(false);
        _close.Dispose();
    }
}
