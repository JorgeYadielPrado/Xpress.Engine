using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy;

/// <summary>Ajustes de memoria de la fachada: delegan en <see cref="MemoryManager"/>.</summary>
public sealed partial class CopyEngine
{
    /// <summary>La memoria del engine: presupuestos, topes por destino y reserva del sistema.</summary>
    internal MemoryManager Ram { get; }

    // Los presupuestos de los destinos aislados vivos, leídos con el candado del núcleo.
    private IReadOnlyList<RamBudget> IsolatedBudgets()
    {
        lock (Sync) return [.. _state.Targets.Select(t => t.IsolatedBudget).OfType<RamBudget>()];
    }

    /// <summary>
    /// La memoria del engine: el nivel, los valores efectivos y lo que se puede cambiar en marcha
    /// (topes por destino, reserva del sistema, modo).
    /// </summary>
    public EngineMemory Memory { get; }
}
