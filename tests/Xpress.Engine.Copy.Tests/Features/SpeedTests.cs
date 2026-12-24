using Xpress.Engine.Copy.Features.Progress;
using Speed = Xpress.Engine.Copy.Features.Progress.TargetSpeed;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>La velocidad de un destino, sin disco ni reloj.</summary>
public sealed class SpeedTests
{
    private const long _mb = 1024 * 1024;

    private sealed class Run
    {
        private DateTimeOffset _now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        private long _written;
        public Speed Speed { get; } = new();

        public Run() => Speed.Pass(_now, 0, working: false, writing: false);

        public Run For(double seconds, long bytes = 0, bool working = true, bool writing = true)
        {
            _now += TimeSpan.FromSeconds(seconds);
            _written += bytes;
            Speed.Pass(_now, _written, working, writing);
            return this;
        }
    }

    [Fact]
    public void Pausing_or_having_nothing_to_do_neither_lowers_nor_resets_the_average()
    {
        var run = new Run().For(1, 40 * _mb).For(1, 40 * _mb);
        Assert.Equal(40 * _mb, run.Speed.Average, 0.1);
        run.For(600, working: false, writing: false);
        Assert.Equal((40.0 * _mb, TimeSpan.FromSeconds(2)), (run.Speed.Average, run.Speed.Working));
        Assert.Equal(0, run.Speed.Current);
        run.For(2, 20 * _mb);
        Assert.Equal(25 * _mb, run.Speed.Average, 0.1);                        // 100 MB en 4 s
    }

    [Fact]
    public void There_is_no_average_until_one_second() =>
        Assert.Equal((0.0, true), (new Run().For(0.5, 90 * _mb).Speed.Average, new Run().For(0.5, 90 * _mb).For(0.5).Speed.Average > 0));

    [Fact]
    public void The_current_speed_is_the_last_three_whole_seconds()
    {
        var run = new Run();
        for (var i = 0; i < 10; i++)
        {
            run.For(0.5, 20 * _mb);
        }

        Assert.Equal(40 * _mb, run.Speed.Current, 0.1);
        run.For(0.5);                                                          // a mitad de un segundo no baila
        Assert.Equal(40 * _mb, run.Speed.Current, 0.1);
        run.For(0.5).For(1).For(1);
        Assert.Equal(0, run.Speed.Current);                                   // tres segundos sin escribir
        Assert.True(run.Speed.Average > 20 * _mb);                             // la de la sesión no cae de golpe
    }

    [Fact]
    public void After_a_pause_the_current_speed_starts_clean()
    {
        var run = new Run().For(1, 40 * _mb).For(1, 40 * _mb);
        Assert.Equal(0, run.For(0.1, working: false, writing: true).Speed.Current);   // en pausa, 0 al momento
        Assert.Equal(4 * _mb, run.For(1, 4 * _mb).Speed.Current, 0.1);
    }

    // Trabaja mientras espera su turno (sin escribir): ese tiempo cuenta, y así lo que queda es realista.
    [Fact]
    public void Waiting_for_its_turn_counts_as_working()
    {
        var run = new Run().For(1, 40 * _mb).For(1, writing: false);
        Assert.Equal((20.0 * _mb, 0.0), (run.Speed.Average, run.Speed.Current));
    }

    [Theory]
    [InlineData(5, true, true)]
    [InlineData(5, false, false)]
    [InlineData(0, true, false)]
    public void It_works_if_it_has_something_to_do_and_can(int open, bool canStart, bool works) =>
        Assert.Equal(works, new TargetProgress { Open = open, CanStart = canStart }.Works);
}
