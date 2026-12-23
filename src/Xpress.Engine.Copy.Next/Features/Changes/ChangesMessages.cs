using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Changes;

/// <summary>Alguien va a tocar estas rutas (relativas) de un destino. Es también su resguardo: se devuelve al acabar.</summary>
/// <param name="waitForOpen">Si algo de ahí se copia o espera turno, esperar a que termine en vez de negarse.</param>
internal sealed class ChangeTicket(TargetId target, IReadOnlyList<string> items, bool waitForOpen)
{
    private readonly TaskCompletionSource<ChangeRefusal?> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TargetId Target { get; } = target;
    public IReadOnlyList<string> Items { get; } = items;
    public bool WaitForOpen { get; } = waitForOpen;

    /// <summary>Se completa cuando ya se puede tocar el disco (null), o con por qué no.</summary>
    public Task<ChangeRefusal?> Started => _started.Task;

    public void Reply(ChangeRefusal? refusal) => _started.TrySetResult(refusal);
}

/// <summary>Por qué no se puede tocar.</summary>
internal sealed record ChangeRefusal(TextKey Why, string? Detail = null);

internal sealed record StartChange(ChangeTicket Ticket) : ICommand;

/// <summary>Se acabó de tocar (o se dejó antes de empezar).</summary>
internal sealed record EndChange(ChangeTicket Ticket) : ICommand;

/// <summary>Se empieza a tocar esto en un destino: no empieza ficheros, y lo que «ya estaba» ahí no vale.</summary>
internal sealed record ChangeStarted(TargetId Target, IReadOnlyList<string> Items) : IFact;

/// <summary>Se acabó (de esas mismas rutas); lo que falta en el disco ya se contó.</summary>
internal sealed record ChangeEnded(TargetId Target, IReadOnlyList<string> Items) : IFact;

/// <summary>Ya se mandó parar para este cambio: falta que acabe el trozo que se esté escribiendo.</summary>
internal sealed record ChangeUnderway(ChangeTicket Ticket) : IFact;
