using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Pause;

/// <summary>Pausa un destino: en el acto (lo que escribe se corta y vuelve a la cola) o entre ficheros.</summary>
internal sealed record PauseTarget(TargetId Target, PauseAt At) : ICommand;

/// <summary>Reanuda un destino. Con el motor en pausa general, espera a que se reanude el motor.</summary>
internal sealed record ResumeTarget(TargetId Target) : ICommand;

/// <summary>Pausa general: todos los destinos paran en el acto; al reanudar, cada uno vuelve a lo suyo.</summary>
internal sealed record PauseAll : ICommand;

/// <summary>Quita la pausa general.</summary>
internal sealed record ResumeAll : ICommand;

/// <summary>Si un destino (o, sin destino, el motor) se ve en pausa.</summary>
internal sealed record GetPaused(TargetId? Target) : IRequest<bool>;

/// <summary>
/// Cambió lo que un destino puede hacer: empezar ficheros nuevos y si lo que escribe tiene que parar ya.
/// </summary>
internal sealed record TargetGateChanged(TargetId Target, bool CanStart, bool MustStop) : IFact;
