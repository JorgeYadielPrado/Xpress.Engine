using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Retry;

/// <summary>Vuelve a planificar lo que falló hacia un destino, en la tirada <paramref name="Job"/>. Contesta false si no había nada.</summary>
internal sealed record RetryFailed(TargetId Target, JobId Job) : IRequest<bool>;

/// <summary>Lo que falló hacia un destino vuelve a planificarse: a mano, o solo porque el destino volvió.</summary>
internal sealed record FailedBack(JobId Job, TargetId Target, int Files, bool Auto) : IFact;
