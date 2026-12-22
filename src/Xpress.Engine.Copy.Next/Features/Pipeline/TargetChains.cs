using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// Lo que escribe cada destino, en cadena: un destino escribe sus ficheros de uno en uno y en el orden
/// en que se le dieron, vengan de una copia directa o de un carril compartido. Solo lo tocan los
/// ejecutores de efectos, que corren en el hilo del coordinador: no necesita candado.
/// </summary>
internal sealed class TargetChains(BackgroundWork work)
{
    private readonly Dictionary<TargetId, TargetLine> _lines = [];

    public void Register(Routes routes)
    {
        routes.Effect<HoldTarget>(hold => Of(hold.Target).Hold.Set(hold.Held));
        routes.Effect<ForgetTarget>(forget => _lines.Remove(forget.Target));
    }

    /// <summary>Lo que lleva un destino.</summary>
    public TargetLine Of(TargetId target)
    {
        if (!_lines.TryGetValue(target, out var line)) _lines[target] = line = new TargetLine();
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
