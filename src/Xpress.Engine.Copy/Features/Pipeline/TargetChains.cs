using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Dispatch;
using Xpress.Engine.Copy.Features.Progress;

namespace Xpress.Engine.Copy.Features.Pipeline;

/// <summary>
/// Lo que escribe cada destino, en cadena: un destino escribe sus ficheros de uno en uno y en el orden
/// en que se le dieron, vengan de una copia directa o de un carril compartido. Solo lo tocan los
/// ejecutores de efectos, que corren en el hilo del coordinador: no necesita candado.
/// </summary>
/// <param name="limit">Cuánto se espera a que uno parado acabe lo que tiene entre manos.</param>
internal sealed class TargetChains(BackgroundWork work, IInbox inbox, TimeSpan limit, TimeProvider time)
{
    private readonly Dictionary<TargetId, TargetLine> _lines = [];

    public void Register(Routes routes)
    {
        routes.Effect<HoldTarget>(hold =>
        {
            var line = Of(hold.Target);
            line.Hold.Set(hold.Held);
            if (hold.Held && line.IsAwaited)
            {
                inbox.Post(new InTheWay(hold.Target));
            }
        });
        routes.Fact<PhotoTaken>((f, _) =>
        {
            foreach (var (id, line) in _lines)
            {
                f.Draft.Of(id).Ram = f.Draft.Of(id).Ram with { InUse = line.Ram.Used };
            }
        });
        routes.Effect<WhenQuiet>(when => work.Track(TellAsync(Task.WhenAll(when.Targets.Select(t => Of(t).Hold.Quiet).ToList()), when.Reached)));
        routes.Effect<ForgetTarget>(forget => _lines.Remove(forget.Target));
    }

    private async Task TellAsync(Task quiet, Action reached)
    {
        try
        {
            await quiet.WaitAsync(limit, time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Una escritura colgada: quien quiere borrar no espera más por ella.
        }
        finally
        {
            reached();
        }
    }

    /// <summary>Lo que lleva un destino.</summary>
    public TargetLine Of(TargetId target)
    {
        if (!_lines.TryGetValue(target, out var line))
        {
            _lines[target] = line = new TargetLine();
        }

        return line;
    }

    /// <summary>Encadena <paramref name="next"/> detrás de lo que el destino tenga pendiente.</summary>
    public void Then(TargetId target, Func<Task> next)
    {
        var line = Of(target);
        line.Tail = RunAfterAsync(line.Tail, next);
        work.Track(line.Tail);
    }

    /// <summary>Una tarea suelta de E/S (un lector compartido): se espera al cerrar y sus fallos se informan.</summary>
    public void Track(Task task) => work.Track(task);

    private static async Task RunAfterAsync(Task previous, Func<Task> next)
    {
        // Lo anterior informa de sus propios fallos; aquí solo se espera a que termine.
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await Task.Yield();   // nunca en el hilo de quien encadena
        await next().ConfigureAwait(false);
    }
}
