namespace Xpress.Engine.Copy.Next.Features.Dispatch;

/// <summary>Un fichero que el lector de un volumen puede leer ya, con lo que cuenta para elegirlo.</summary>
/// <param name="Priority">La mayor prioridad entre los destinos que lo recibirían.</param>
/// <param name="AllReady">Entran todos los destinos que lo esperan (ninguno se queda para otra lectura).</param>
/// <param name="Ready">Cuántos destinos lo recibirían en esta lectura.</param>
internal readonly record struct ReadOption(SourceEntry Entry, int Priority, bool AllReady, int Ready);

/// <summary>
/// El orden de Xpress al elegir, puro: lo pedido primero (en el orden en que se pidió), el destino con más
/// prioridad, el fichero al que entran todos sus destinos, el que va a más destinos y el que llegó antes.
/// </summary>
internal static class PickRules
{
    /// <summary>El orden en que los destinos libres toman sus copias directas (la prioridad no cuenta: cada uno copia lo suyo).</summary>
    public static int CompareDirect(SourceEntry a, SourceEntry b)
    {
        var first = FirstKey(a).CompareTo(FirstKey(b));
        if (first != 0) return first;
        var fanout = b.Fanout.CompareTo(a.Fanout);
        return fanout != 0 ? fanout : a.First.Value.CompareTo(b.First.Value);
    }

    /// <summary>Si <paramref name="a"/> se lee antes que <paramref name="b"/>.</summary>
    public static bool Beats(ReadOption a, ReadOption b)
    {
        var first = FirstKey(a.Entry).CompareTo(FirstKey(b.Entry));
        if (first != 0) return first < 0;
        if (a.Priority != b.Priority) return a.Priority > b.Priority;
        if (a.AllReady != b.AllReady) return a.AllReady;
        if (a.Ready != b.Ready) return a.Ready > b.Ready;
        return a.Entry.First.Value < b.Entry.First.Value;
    }

    private static long FirstKey(SourceEntry entry) => entry.FirstOrder == 0 ? long.MaxValue : entry.FirstOrder;
}
