using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Jobs;

namespace Xpress.Engine.Copy.Features.KeepAwake;

/// <summary>
/// Cuándo no puede dormirse el equipo: mientras quede trabajo, sin excepciones. También en pausa y también si se espera a que vuelva un
/// disco: dormido no lo notaría.
/// </summary>
internal sealed class KeepAwakeFeature
{
    private readonly HashSet<JobId> _jobs = [];

    public void Register(Routes routes)
    {
        routes.Fact<PathsToPlan>((f, turn) => Start(f.Id, turn));
        routes.Fact<FixedToPlan>((f, turn) => Start(f.Id, turn));
        routes.Fact<JobEnded>((f, turn) =>
        {
            if (_jobs.Remove(f.Id) && _jobs.Count == 0)
            {
                turn.Run(new StayAwake(false));
            }
        });
    }

    private void Start(JobId job, Turn turn)
    {
        if (_jobs.Add(job) && _jobs.Count == 1)
        {
            turn.Run(new StayAwake(true));
        }
    }
}
