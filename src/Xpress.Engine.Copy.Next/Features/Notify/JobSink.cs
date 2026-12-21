using System.Threading.Channels;

namespace Xpress.Engine.Copy.Next.Features.Notify;

/// <summary>
/// A dónde van los eventos de una tirada y cómo se avisa de que terminó. Escribir nunca bloquea; la
/// tarea de fin continúa en otro hilo (nunca en el del coordinador).
/// </summary>
internal sealed class JobSink
{
    private readonly Channel<CopyEvent> _events = Channel.CreateUnbounded<CopyEvent>(new UnboundedChannelOptions { SingleReader = false, SingleWriter = true });
    private readonly TaskCompletionSource<JobResult> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ChannelReader<CopyEvent> Events => _events.Reader;

    public Task<JobResult> Completion => _done.Task;

    public void Write(CopyEvent e) => _events.Writer.TryWrite(e);

    public void Finish(JobResult result)
    {
        _events.Writer.TryComplete();
        _done.TrySetResult(result);
    }
}
