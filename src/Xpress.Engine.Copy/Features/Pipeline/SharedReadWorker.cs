using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Dispatch;

namespace Xpress.Engine.Copy.Features.Pipeline;

/// <summary>
/// El lector compartido de un volumen (<see cref="ReadShared"/>): lee un fichero una sola vez (<see cref="FileReading"/>) y
/// cada destino escribe el suyo en su turno (<see cref="LaneWriting"/>). Cuánta RAM usa y cuánto cabe en cada carril ya lo
/// decidió el reparto antes de empezar (<c>ReadRamRules</c>).
/// </summary>
internal sealed class SharedReadWorker(PipelineContext io, BlockPool pool, Func<long, IReadWatch> watch)
{
    private readonly FileReading _reading = new(io);
    private readonly LaneWriting _writing = new(io);

    public void Register(Routes routes) => routes.Effect<ReadShared>(read =>
    {
        // Cada carril se encadena ya (en el hilo del coordinador), en el orden en que se repartió.
        var lanes = read.Lanes.Select(spec => new Lane(spec, io.Chains.Of(spec.Target), io.Tokens.Open(spec.Id, spec.Target))).ToList();
        foreach (var lane in lanes)
        {
            io.Chains.Then(lane.Spec.Target, () => _writing.RunAsync(lane, read.Source, read.Length, bytes => io.Inbox.Post(new LaneWrote(lane.Spec.Id, bytes))));
        }

        io.Chains.Track(ReadAsync(read, lanes));
    });

    private async Task ReadAsync(ReadShared read, IReadOnlyList<Lane> lanes)
    {
        var done = false;
        try
        {
            done = await _reading.RunAsync(new ReadOrder(read.Source, read.Length, lanes, pool, new ReadBudget(read.Budget), read.KeepFreeRam, read.Original, read.From, watch(read.Id))).ConfigureAwait(false);
        }
        finally
        {
            io.Inbox.Post(new SharedReadDone(read.Id, Failed: !done));
        }
    }
}
