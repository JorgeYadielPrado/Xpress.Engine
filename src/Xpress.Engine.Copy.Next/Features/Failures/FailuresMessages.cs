using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Failures;

/// <summary>Se reintenta: es el intento <paramref name="Attempt"/> que falla (empieza en 1).</summary>
internal sealed record Retrying(TransferInfo Transfer, int Attempt, ReasonCode Code, string? Detail) : IFact;

/// <summary>Le toca reintentar (lo entrega el temporizador central).</summary>
internal sealed record RetryDue(TransferId Id) : ICommand;

/// <summary>Ya puede volver a la cola.</summary>
internal sealed record RetryReady(TransferId Id) : IFact;

/// <summary>No se reintenta más (error definitivo o sin intentos): falla con esta razón.</summary>
internal sealed record GaveUp(TransferId Id, ReasonCode Code, string? Detail) : IFact;
