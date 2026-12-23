using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.KeepAwake;

/// <summary>Que el equipo no se duerma, o que ya puede.</summary>
internal sealed record StayAwake(bool On) : IEffect;
