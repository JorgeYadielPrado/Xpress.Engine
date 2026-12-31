using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Failures;

/// <summary>Se reintenta: es el intento <paramref name="Attempt"/> que falla (empieza en 1).</summary>
internal sealed record Retrying(TransferInfo Transfer, int Attempt, ReasonCode Code, string? Detail) : IFact;

/// <summary>Le toca reintentar (lo entrega el temporizador central).</summary>
internal sealed record RetryDue(TransferId Id) : ICommand;

/// <summary>Ya puede volver a la cola.</summary>
internal sealed record RetryReady(TransferId Id) : IFact;

/// <summary>No se reintenta más (error definitivo o sin intentos): falla con esta razón.</summary>
internal sealed record GaveUp(TransferId Id, ReasonCode Code, string? Detail, bool Permanent) : IFact;

/// <summary>El origen de esta transferencia no responde: espera a que vuelva, sin gastar intentos.</summary>
internal sealed record WaitingForSource(TransferInfo Transfer) : IFact;

/// <summary>Su destino está ocupado con otra cosa: espera su turno, sin gastar intentos. Se avisa una vez.</summary>
internal sealed record WaitingForTurn(TransferInfo Transfer) : IFact;

/// <summary>
/// Un disco de origen no está: no se le pide nada hasta que vuelva. O volvió, o ya nadie quiere nada de él
/// (<paramref name="Forgotten"/>).
/// </summary>
internal sealed record SourceAway(string Volume, bool IsAway, bool Forgotten = false) : IFact;

/// <summary>¿Responde la raíz de este volumen de origen? (E/S, con plazo: lo hace su trabajador).</summary>
internal sealed record ProbeSource(string Volume) : IEffect;

/// <summary>Lo que contestó la sonda del origen.</summary>
/// <param name="ComesBack">Si no responde, se le espera.</param>
internal sealed record SourceProbed(string Volume, bool Responds, bool ComesBack = true) : ICommand;

/// <summary>Le toca volver a mirar un origen caído (lo entrega el temporizador central).</summary>
internal sealed record ProbeSourceDue(string Volume) : ICommand;
