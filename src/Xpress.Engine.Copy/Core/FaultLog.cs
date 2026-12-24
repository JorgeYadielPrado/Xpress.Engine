namespace Xpress.Engine.Copy.Core;

/// <summary>Los fallos que no son de ningún fichero: de una pieza del motor. No lo paran, pero no pasan en silencio. Pieza hoja segura entre hilos.</summary>
internal sealed class FaultLog(TimeProvider time)
{
    private EngineHealth _now = EngineHealth.Fine;

    public EngineHealth Now => Volatile.Read(ref _now);

    public void Add(Exception error, object source)
    {
        System.Diagnostics.Trace.TraceError("Xpress.Engine.Copy fault in {0}: {1}", source, error);
        var message = error.GetBaseException().Message;
        while (true)
        {
            var before = Volatile.Read(ref _now);
            if (Interlocked.CompareExchange(ref _now, new EngineHealth(before.Faults + 1, message, time.GetUtcNow()), before) == before)
            {
                return;
            }
        }
    }
}
