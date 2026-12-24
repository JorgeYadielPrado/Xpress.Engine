namespace Xpress.Engine.Copy.Features.Dispatch;

/// <summary>Un fichero que el lector de un volumen puede leer ya, con lo que cuenta para elegirlo.</summary>
/// <param name="Priority">La mayor prioridad entre los destinos que lo recibirían.</param>
/// <param name="AllReady">Entran todos los destinos que lo esperan (ninguno se queda para otra lectura).</param>
/// <param name="Ready">Cuántos destinos lo recibirían en esta lectura.</param>
internal readonly record struct ReadOption(SourceEntry Entry, int Priority, bool AllReady, int Ready);

/// <summary>
/// El orden al elegir, puro: lo pedido primero (en el orden en que se pidió), el destino con más prioridad, el fichero que se puede dar
/// ya a más destinos, el que no deja a ninguno para otra lectura y el que llegó antes.
/// </summary>
internal static class PickRules
{
    /// <summary>Cuánto de lo que espera cada destino se mira al elegir: elegir no recorre la cola entera.</summary>
    public const int Window = 64;

    /// <summary>Lo mismo para un disco que ayuda: puede tener solo lo de más atrás.</summary>
    public const int HelperWindow = 1000;

    /// <summary>El orden en que los destinos libres toman sus copias directas (la prioridad no cuenta: cada uno copia lo suyo).</summary>
    public static int CompareDirect(SourceEntry a, SourceEntry b)
    {
        var first = FirstKey(a.FirstOrder).CompareTo(FirstKey(b.FirstOrder));
        if (first != 0)
        {
            return first;
        }

        var fanout = b.Fanout.CompareTo(a.Fanout);
        return fanout != 0 ? fanout : a.First.Value.CompareTo(b.First.Value);
    }

    /// <summary>Si <paramref name="a"/> se lee antes que <paramref name="b"/>.</summary>
    public static bool Beats(ReadOption a, ReadOption b)
    {
        var first = FirstKey(a.Entry.FirstOrder).CompareTo(FirstKey(b.Entry.FirstOrder));
        if (first != 0)
        {
            return first < 0;
        }

        if (a.Priority != b.Priority)
        {
            return a.Priority > b.Priority;
        }

        if (a.Ready != b.Ready)
        {
            return a.Ready > b.Ready;
        }

        if (a.AllReady != b.AllReady)
        {
            return a.AllReady;
        }

        return a.Entry.First.Value < b.Entry.First.Value;
    }

    /// <summary>Lo no pedido va detrás de todo lo pedido.</summary>
    public static long FirstKey(long firstOrder) => firstOrder == 0 ? long.MaxValue : firstOrder;
}
