using Xpress.Engine.Copy.Next.Features.Pause;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>
/// La tabla de estados de la pausa de un destino (<c>PauseStateTests</c> del motor viejo), sin copiar
/// nada: cada combinación de pausa en el acto, entre ficheros y general.
/// </summary>
public sealed class PauseRulesTests
{
    // «Parado»: lo que escribe espera en el mismo byte. Cortar, solo si el dispositivo no está.
    private static void Is(PauseRules p, bool canStart, bool held, bool byItself, bool shown, bool cut = false)
    {
        Assert.Equal(canStart, p.CanStartFile);
        Assert.Equal(held, p.MustHold);
        Assert.Equal(cut, p.MustStop);
        Assert.Equal(byItself, p.ByItself);
        Assert.Equal(shown, p.ShownPaused);
    }

    [Fact]
    public void Running_can_start_and_never_stops() =>
        Is(PauseRules.Running(enginePaused: false), canStart: true, held: false, byItself: false, shown: false);

    [Fact]
    public void Pausing_now_stops_what_is_written_and_resuming_starts_again()
    {
        var paused = PauseRules.Running(false).Pause(PauseAt.Now);
        Is(paused, false, true, true, true);
        Is(paused.Resume(), true, false, false, false);
    }

    [Fact]
    public void Pausing_at_the_next_file_finishes_what_is_running_and_starts_nothing()
    {
        var paused = PauseRules.Running(false).Pause(PauseAt.NextFile);
        Is(paused, canStart: false, held: false, byItself: true, shown: true);
        Is(paused.Resume(), true, false, false, false);
    }

    // Alguien borra o renombra en él: espera en el mismo byte, sin verse como pausa, y sigue solo al acabar el último.
    [Fact]
    public void Being_touched_holds_what_is_written_and_never_cuts_it()
    {
        var touched = PauseRules.Running(false).WithChange(1).WithChange(1);
        Is(touched, canStart: false, held: true, byItself: false, shown: false);
        Is(touched.WithChange(-1), false, true, false, false);
        Is(touched.WithChange(-1).WithChange(-1), true, false, false, false);
        Is(PauseRules.Running(false).Pause(PauseAt.NextFile).WithChange(1).WithChange(-1), false, false, true, true);
    }

    [Fact]
    public void Now_wins_over_next_file_in_either_order()
    {
        Is(PauseRules.Running(false).Pause(PauseAt.Now).Pause(PauseAt.NextFile), false, true, true, true);
        Is(PauseRules.Running(false).Pause(PauseAt.NextFile).Pause(PauseAt.Now), false, true, true, true);
    }

    [Fact]
    public void The_engine_pause_stops_everyone_and_each_goes_back_to_what_it_had()
    {
        var running = PauseRules.Running(false).WithEngine(true);
        var now = PauseRules.Running(false).Pause(PauseAt.Now).WithEngine(true);
        var next = PauseRules.Running(false).Pause(PauseAt.NextFile).WithEngine(true);

        Is(running, false, true, false, true);
        Is(now, false, true, true, true);
        Is(next, false, true, true, true);

        Is(running.WithEngine(false), true, false, false, false);
        Is(now.WithEngine(false), false, true, true, true);      // sigue pausado él, en el acto
        Is(next.WithEngine(false), false, false, true, true);    // vuelve a «entre ficheros»
    }

    [Fact]
    public void Resuming_a_target_during_the_engine_pause_waits_for_the_engine()
    {
        var p = PauseRules.Running(enginePaused: true).Pause(PauseAt.Now).Resume();
        Is(p, false, true, false, true);
        Is(p.WithEngine(false), true, false, false, false);
    }

    [Fact]
    public void Disconnected_stops_at_once_without_showing_as_paused_and_coming_back_resumes()
    {
        var offline = PauseRules.Running(false).WithReadiness(online: false, marked: true);
        Is(offline, canStart: false, held: false, byItself: false, shown: false, cut: true);
        Is(offline.WithReadiness(online: true, marked: true), true, false, false, false);
    }

    [Fact]
    public void Without_its_marker_yet_nothing_starts_and_nothing_is_cut()
    {
        var unmarked = PauseRules.Running(false, unmarked: true);
        Is(unmarked, canStart: false, held: false, byItself: false, shown: false);
        Is(unmarked.WithReadiness(online: true, marked: true), true, false, false, false);
    }

    [Fact]
    public void Coming_back_keeps_a_pause_of_its_own()
    {
        var paused = PauseRules.Running(false).Pause(PauseAt.Now).WithReadiness(false, true).WithReadiness(true, true);
        Is(paused, canStart: false, held: true, byItself: true, shown: true);
    }
}
