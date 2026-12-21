namespace Xpress.Engine.Copy.Next.Core;

/// <summary>
/// Lo que necesita un trabajador que sondea con plazo: a dónde contesta, dónde sigue su trabajo, dónde
/// se dejan las sondas colgadas (cerrar no las espera), los plazos y la hora.
/// </summary>
internal sealed record ProbeKit(IInbox Inbox, BackgroundWork Work, BackgroundWork Abandoned, EngineTimings Timings, TimeProvider Time);
