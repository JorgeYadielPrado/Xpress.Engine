namespace Xpress.Engine.Copy.Next.Core;

/// <summary>Los ids de las tiradas: los comparten quien las pide desde fuera y lo que vuelve a copiarse solo.</summary>
internal sealed class JobIds
{
    private long _last;

    public JobId Next() => new(Interlocked.Increment(ref _last));
}
