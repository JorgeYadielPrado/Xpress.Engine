using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Jobs;
using Xpress.Engine.Copy.Next.Features.Notify;

namespace Xpress.Engine.Copy.Next;

/// <summary>Da a cada tirada su id y su salida de eventos. Lo comparten el motor y sus destinos.</summary>
internal sealed class JobStarter(IInbox inbox)
{
    private long _last;

    /// <summary>Una tirada que ya se escucha, antes de pedir nada: no se pierde ningún evento.</summary>
    public CopyJob Open()
    {
        var id = new JobId(Interlocked.Increment(ref _last));
        var sink = new JobSink();
        inbox.Post(new WatchJob(id, sink));
        return new CopyJob(id, sink, inbox);
    }

    /// <summary>No había nada que copiar: se deja de escuchar.</summary>
    public void Discard(CopyJob job) => inbox.Post(new UnwatchJob(job.Id));
}
