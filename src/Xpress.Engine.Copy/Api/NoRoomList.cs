using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.NoRoom;

namespace Xpress.Engine.Copy;

/// <summary>Lo que no cupo en un destino (<see cref="CopyTarget.NoRoom"/>): espera a que haya sitio.</summary>
internal sealed class NoRoomList
{
    private readonly TargetId _target;
    private readonly IInbox _inbox;
    private readonly JobStarter _jobs;

    internal NoRoomList(TargetId target, IInbox inbox, JobStarter jobs)
    {
        _target = target;
        _inbox = inbox;
        _jobs = jobs;
    }

    /// <summary>Qué hay en ella, en orden.</summary>
    public Task<IReadOnlyList<NoRoomItem>> ItemsAsync() => _inbox.AskAsync(new GetNoRoom(_target));

    /// <summary>
    /// Vuelve a planificarlo, en una tirada nueva: lo que siga sin caber vuelve a la lista. Null si no había nada.
    /// </summary>
    /// <param name="only">Solo estos (<see cref="NoRoomItem.Id"/>); null, todos. Entran en el orden de la lista.</param>
    public async Task<CopyJob?> RequeueAsync(IEnumerable<TransferId>? only = null)
    {
        var job = _jobs.Open();
        if (await _inbox.AskAsync(new RequeueNoRoom(_target, job.Id, only?.ToHashSet())).ConfigureAwait(false))
        {
            return job;
        }

        _jobs.Discard(job);
        return null;
    }

    /// <summary>La vacía. Contesta cuántos había.</summary>
    public Task<int> ClearAsync() => _inbox.AskAsync(new ClearNoRoom(_target));
}
