namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>
/// Los niveles de memoria y sus valores: se resuelven para la RAM del equipo, Básico e Intermedio mandan sobre los valores sueltos, y se
/// cambian en marcha.
/// </summary>
public sealed class MemoryTests
{
    private const long _gb = 1024L * 1024 * 1024;
    private const long _mb = 1024L * 1024;
    private const int _chunk = 7 * 1024 * 1024;

    [Fact]
    public void Basic_is_bounded_with_two_gb_and_a_hard_per_disk_limit()
    {
        var profile = MemoryPresets.For(MemoryPreset.Basic, 24 * _gb, _chunk)!;

        Assert.Equal(new MemoryProfile(MemoryPreset.Basic, MemoryMode.Bounded, 2 * _gb, 512 * _mb, 0, 1 * _gb, LimitRam: true), profile);
    }

    [Fact]
    public void Balanced_uses_throughput_four_gb_and_an_extra_512_mb_per_disk()
    {
        var profile = MemoryPresets.For(MemoryPreset.Balanced, 24 * _gb, _chunk)!;

        Assert.Equal(new MemoryProfile(MemoryPreset.Balanced, MemoryMode.Throughput, 4 * _gb, 512 * _mb, 512 * _mb, 1 * _gb, LimitRam: false), profile);
    }

    [Fact]
    public void The_ceiling_is_trimmed_to_the_machine_ram_minus_the_reserve()
    {
        Assert.Equal(2 * _gb, MemoryPresets.For(MemoryPreset.Basic, 4 * _gb, _chunk)!.SharedRam);
        Assert.Equal(2 * _gb, MemoryPresets.For(MemoryPreset.Basic, 3 * _gb, _chunk)!.SharedRam);
        Assert.Equal(1 * _gb, MemoryPresets.For(MemoryPreset.Basic, 2 * _gb, _chunk)!.SharedRam);
        Assert.Equal(3 * _gb, MemoryPresets.For(MemoryPreset.Balanced, 4 * _gb, _chunk)!.SharedRam);
        // En un equipo mínimo nunca baja del trozo compartido.
        Assert.Equal(_chunk, MemoryPresets.For(MemoryPreset.Basic, 1 * _gb, _chunk)!.SharedRam);
    }

    [Fact]
    public void Advanced_forces_nothing_and_uses_the_loose_values()
    {
        Assert.Null(MemoryPresets.For(MemoryPreset.Advanced, 24 * _gb, _chunk));

        var options = new MemoryOptions { Mode = MemoryMode.Throughput, ProcessRam = 100 * _mb, ExtraRam = 0, KeepFreeRam = 2 * _gb, LimitRam = true };
        var profile = MemoryPresets.Resolve(options, 16 * _gb, _chunk);

        // Sin techo dado: la RAM del equipo menos la reserva.
        Assert.Equal(new MemoryProfile(MemoryPreset.Advanced, MemoryMode.Throughput, 14 * _gb, 100 * _mb, 0, 2 * _gb, true), profile);
        Assert.Equal(_chunk, MemoryPresets.Resolve(new MemoryOptions { SharedRam = 1 }, 16 * _gb, _chunk).SharedRam);
    }

    [Fact]
    public void A_disk_fills_up_to_its_own_ram_plus_the_extra()
    {
        var profile = new MemoryProfile(MemoryPreset.Advanced, MemoryMode.Bounded, 4 * _gb, 512 * _mb, 256 * _mb, 0, false);

        Assert.Equal(512 * _mb, profile.RamOf(new TargetConfig(), _chunk));
        Assert.Equal(768 * _mb, profile.CapOf(new TargetConfig(), _chunk));
        Assert.Equal(356 * _mb, profile.CapOf(new TargetConfig { MaxRam = 100 * _mb }, _chunk));
        Assert.Equal(_chunk + 256 * _mb, profile.CapOf(new TargetConfig { MaxRam = 1 }, _chunk));   // nunca menos de un trozo
    }

    [Theory]
    [InlineData(4, "basic")]
    [InlineData(8, "balanced")]
    [InlineData(16, "advanced")]
    public void The_recommendation_follows_the_machine_ram(int ramGb, string expected) =>
        Assert.Equal(expected, MemoryPresets.Name(MemoryPresets.Recommend(ramGb * _gb)));

    [Fact]
    public void Names_round_trip_and_unknown_names_do_not_parse()
    {
        foreach (var preset in MemoryPresets.All)
        {
            Assert.True(MemoryPresets.TryParse(MemoryPresets.Name(preset), out var parsed));
            Assert.Equal(preset, parsed);
        }
        Assert.False(MemoryPresets.TryParse("nope", out _));
        Assert.False(MemoryPresets.TryParse(null, out _));
    }

    [Fact]
    public void Impossible_values_are_rejected_with_their_text()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MemoryOptions { SharedRam = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new MemoryOptions { ProcessRam = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new MemoryOptions { ExtraRam = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new MemoryOptions { KeepFreeRam = -1 });
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new TargetConfig { MaxRam = 0 });
        Assert.Equal(nameof(TextKey.MaxRamPositive), error.Data[Texts.KeyData]);
    }

    [Fact]
    public async Task Creating_the_engine_with_a_preset_applies_its_resolved_values()
    {
        await using var engine = CopyEngine.Create(new EngineOptions { Memory = new() { Preset = MemoryPreset.Basic } });

        Assert.Equal(MemoryPresets.For(MemoryPreset.Basic, MemoryPresets.MachineRam(), _chunk), await engine.Memory.ProfileAsync());
    }

    [Fact]
    public async Task Changing_preset_updates_hot_values_and_reports_the_ceiling_for_a_restart()
    {
        await using var engine = CopyEngine.Create(new EngineOptions { Memory = new() { Preset = MemoryPreset.Basic } });
        var balanced = MemoryPresets.For(MemoryPreset.Balanced, MemoryPresets.MachineRam(), _chunk)!;

        var restart = await engine.Memory.ApplyAsync(balanced);

        Assert.Equal(balanced.SharedRam != MemoryPresets.For(MemoryPreset.Basic, MemoryPresets.MachineRam(), _chunk)!.SharedRam, restart);
        Assert.Equal(balanced, await engine.Memory.ProfileAsync());
    }

    [Fact]
    public async Task A_preset_cannot_be_left_half_applied_by_the_caller()
    {
        await using var engine = CopyEngine.Create(new EngineOptions { Memory = new() { Preset = MemoryPreset.Basic } });

        await engine.Memory.ApplyAsync(new MemoryProfile(MemoryPreset.Balanced, MemoryMode.Bounded, 1 * _gb, 256 * _mb, 0, 0, true));

        // El motor vuelve a resolver Intermedio: no acepta los valores sueltos del cliente.
        Assert.Equal(MemoryPresets.For(MemoryPreset.Balanced, MemoryPresets.MachineRam(), _chunk), await engine.Memory.ProfileAsync());
    }

    [Fact]
    public async Task Turning_on_limited_ram_in_flight_bounds_the_next_files()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/a.bin", 3 * 1024 * 1024, seed: 1);
        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 64 * 1024 });
        var target = await engine.AddTargetAsync(dst.Path, new TargetConfig { SmallFiles = SmallFileCopy.Shared });
        var current = await engine.Memory.ProfileAsync();

        Assert.False(await engine.Memory.ApplyAsync(current with { LimitRam = true, ProcessRam = 128 * 1024 }));
        var result = await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion
            .WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        Assert.Equal(1, result.Completed);
        Assert.True((await engine.Memory.ProfileAsync()).LimitRam);
        Assertions.SameTree(Path.Combine(src.Path, "Show"), Path.Combine(dst.Path, "Show"));
    }
}
