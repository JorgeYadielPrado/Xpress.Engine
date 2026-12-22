namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// La RAM reservada de una lectura, en trozos (<see cref="ReadShared.Budget"/>). El lector toma
/// uno por cada trozo que lee y lo devuelve el último carril que lo suelta: solo espera a sus propios
/// carriles, nunca a otra lectura. Pieza hoja segura entre hilos.
/// </summary>
internal sealed class ReadBudget(int chunks)
{
    private readonly SemaphoreSlim _room = new(chunks, chunks);
    private readonly Pulse _given = new();
    private int _inUse;

    /// <summary>Trozos de esta lectura aún sin soltar.</summary>
    public int InUse => Volatile.Read(ref _inUse);

    /// <summary>Se completa cuando se suelte el próximo trozo.</summary>
    public Task NextReturn => _given.Next;

    public async ValueTask TakeAsync(CancellationToken cancellationToken)
    {
        await _room.WaitAsync(cancellationToken).ConfigureAwait(false);
        Interlocked.Increment(ref _inUse);
    }

    public void Give()
    {
        Interlocked.Decrement(ref _inUse);
        _room.Release();
        _given.Fire();
    }
}
