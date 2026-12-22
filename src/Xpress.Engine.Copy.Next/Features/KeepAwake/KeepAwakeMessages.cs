using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.KeepAwake;

/// <summary>Que el equipo no se duerma, o que ya puede.</summary>
internal sealed record StayAwake(bool On) : IEffect;
