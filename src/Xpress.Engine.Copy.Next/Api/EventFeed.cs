using System.Diagnostics.CodeAnalysis;
using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next;

/// <summary>Los eventos del motor desde que se abrió, para leerlos al ritmo de cada uno. Los que no se leen se guardan: hay que cerrarlo.</summary>
internal sealed class EventFeed : IDisposable
{
    private readonly EventHub<CopyEvent>.Subscription _events;

    internal EventFeed(EventHub<CopyEvent>.Subscription events) => _events = events;

    /// <summary>El siguiente, si ya pasó. No espera.</summary>
    public bool TryRead([NotNullWhen(true)] out CopyEvent? happened) => _events.Reader.TryRead(out happened);

    /// <summary>Espera a que haya alguno por leer. False: se cerró esto o el motor, y ya no habrá más.</summary>
    public Task<bool> WaitAsync() => _events.Reader.WaitToReadAsync().AsTask();

    public void Dispose() => _events.Dispose();
}
