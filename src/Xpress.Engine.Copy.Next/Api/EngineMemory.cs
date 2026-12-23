using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Memory;
using Xpress.Engine.Copy.Next.Features.Pipeline;

namespace Xpress.Engine.Copy.Next;

/// <summary>La memoria del motor (<see cref="CopyEngine.Memory"/>): cómo se reparte y cuánta usa.</summary>
internal sealed class EngineMemory
{
    private readonly IInbox _inbox;
    private readonly BlockPool _blocks;

    internal EngineMemory(IInbox inbox, BlockPool blocks)
    {
        _inbox = inbox;
        _blocks = blocks;
    }

    /// <summary>
    /// La vigente. Su techo (<see cref="MemoryProfile.SharedRam"/>) es el objetivo: el efectivo es el del motor creado.
    /// </summary>
    public Task<MemoryProfile> ProfileAsync() => _inbox.AskAsync(new GetMemory());

    /// <summary>
    /// La cambia en marcha, para lo que empiece después. Un preset se vuelve a resolver para este equipo (no se aceptan
    /// valores sueltos a medias). Devuelve si el techo cambia y hace falta crear el motor de nuevo para tenerlo.
    /// </summary>
    public Task<bool> ApplyAsync(MemoryProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return _inbox.AskAsync(new ApplyMemory(MemoryPresets.Checked(profile, _blocks.Chunk)));
    }

    /// <summary>RAM de trozos compartidos en uso: leída y aún sin escribir (sin trabajo, 0).</summary>
    internal long InUse => (long)_blocks.InUse * _blocks.Chunk;

    /// <summary>Bytes de memoria nativa pedidos al sistema (0 con búferes gestionados o sin trabajo).</summary>
    internal long NativeLiveBytes => _blocks.Native ? _blocks.LiveBytes : 0;

    /// <summary>Búferes de trozos compartidos en uso y guardados (diagnóstico: sin trabajo, los dos a 0).</summary>
    internal (int InUse, int Idle) Blocks => (_blocks.InUse, _blocks.Idle);
}
