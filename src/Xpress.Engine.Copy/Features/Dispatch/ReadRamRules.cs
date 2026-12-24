namespace Xpress.Engine.Copy.Features.Dispatch;

/// <summary>Lo que una lectura compartida reserva del techo de RAM y cuánto cabe en cada carril.</summary>
/// <param name="Budget">Trozos reservados para la lectura entera.</param>
/// <param name="Lanes">Trozos que caben en el carril de cada destino, en el mismo orden.</param>
internal sealed record ReadPlan(int Budget, IReadOnlyList<int> Lanes);

/// <summary>
/// Cuánta RAM toma una lectura compartida, decidido antes de empezarla. Una lectura no empieza si no cabe:
/// así nunca se queda a medias esperando RAM que tiene otra lectura (se colgaría ahí con
/// dos orígenes y el techo lleno). Puro: sin E/S ni hora.
/// <list type="bullet">
/// <item><b>Lo mínimo</b> para no frenar: el carril más grande (la RAM de su destino más la extra) más el
/// trozo que se escribe y el que el lector tiene en la mano; nunca más que el fichero.</item>
/// <item><b>Lo que quiere</b>: el fichero entero con «rendimiento», o si en acotado cabe en la RAM libre del
/// sistema (menos la reserva) y no se limita la RAM; si no, lo mínimo.</item>
/// <item>Si lo libre del techo llega a lo mínimo, toma lo que quiere hasta donde llegue. Si no llega y no
/// hay otra lectura con RAM reservada, empieza igual con lo que haya (al menos un trozo): solo, nunca
/// se cuelga. Si no, espera a que otra lectura devuelva la suya.</item>
/// </list>
/// </summary>
internal static class ReadRamRules
{
    public static ReadPlan? Plan(MemoryProfile memory, int chunk, long? freeRam, int reserved, long length, IReadOnlyList<long> laneCaps)
    {
        var ceiling = (int)Math.Clamp(memory.SharedRam / chunk, 1, int.MaxValue);
        var fileChunks = ChunksOf(length, chunk);
        var capChunks = laneCaps.Select(cap => ChunksOf(cap, chunk)).ToList();
        var least = Math.Min(fileChunks + 1, capChunks.DefaultIfEmpty(1).Max() + 2);
        var whole = memory.Mode == MemoryMode.Throughput
            || (!memory.LimitRam && freeRam is long free && length <= free - memory.KeepFreeRam);
        var want = whole ? fileChunks + 1 : least;

        var room = ceiling - reserved;
        int budget;
        if (room >= least)
        {
            budget = Math.Min(want, room);
        }
        else if (reserved == 0)
        {
            budget = Math.Max(1, Math.Min(want, ceiling));
        }
        else
        {
            return null;
        }

        // Con el fichero entero reservado, cada carril puede tenerlo entero; si no, en acotado, su RAM.
        var lanes = capChunks.Select(cap =>
            budget > fileChunks && whole ? fileChunks
            : memory.Mode == MemoryMode.Throughput ? budget
            : Math.Clamp(cap, 1, budget)).ToList();
        return new ReadPlan(budget, lanes);
    }

    private static int ChunksOf(long bytes, int chunk) => (int)Math.Clamp((bytes + chunk - 1) / chunk, 1, int.MaxValue);
}
