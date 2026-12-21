using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Tests.Core;

/// <summary>Un buzón con su coordinador, para probar el núcleo con features de juguete.</summary>
internal sealed class Rig : IInbox, IAsyncDisposable
{
    private readonly Inbox _inbox = new();
    private readonly Coordinator _coordinator;

    public Rig(Routes routes, TimeProvider time, Action<Exception, object> fault) =>
        _coordinator = new Coordinator(_inbox, routes, time, fault);

    public bool Post(ICommand command) => _inbox.Post(command);

    public Task<TResult> AskAsync<TResult>(IRequest<TResult> request) => _inbox.AskAsync(request);

    public ValueTask DisposeAsync() => _coordinator.DisposeAsync();
}
