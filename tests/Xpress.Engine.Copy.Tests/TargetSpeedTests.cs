using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy.Tests;

/// <summary>La velocidad del momento dice lo que pasa en el dispositivo: en pausa, 0.</summary>
public sealed class TargetSpeedTests
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(3);

    [Fact]
    public void A_paused_target_shows_no_current_speed_and_keeps_its_average()
    {
        var speed = new TargetSpeed(SystemClock.Instance);
        for (var i = 0; i < 6; i++)
        {
            speed.AddWritten(1_000_000);
            speed.Update(Tick, writing: true, paused: false, idle: false, Window);
        }
        Assert.True(speed.Current > 0);
        var average = speed.Average;

        // Pausado a mitad de fichero: el fichero sigue «en curso», pero no se escribe nada.
        speed.Update(Tick, writing: true, paused: true, idle: false, Window);

        Assert.Equal(0, speed.Current);
        Assert.Equal(average, speed.Average);   // la media de la sesión no baja por pausar
    }
}
