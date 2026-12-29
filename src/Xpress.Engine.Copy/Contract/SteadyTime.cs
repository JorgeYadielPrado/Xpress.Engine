namespace Xpress.Engine.Copy;

/// <summary>
/// Un reloj para medir esperas: solo avanza, aunque cambien la hora del equipo. No dice qué día es; para eso,
/// <see cref="TimeProvider.GetUtcNow"/>.
/// </summary>
internal static class SteadyTime
{
    public static DateTimeOffset Steady(this TimeProvider time) => DateTimeOffset.UnixEpoch + time.GetElapsedTime(0);
}
