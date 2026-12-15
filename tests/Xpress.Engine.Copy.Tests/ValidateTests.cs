namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// Una app puede comprobar sus ajustes antes de crear nada (<c>Validate()</c>), y el engine mira lo
/// mismo al crear, copiar y añadir destinos: el mismo código en los dos sitios.
/// </summary>
public sealed class ValidateTests
{
    [Fact]
    public void The_defaults_are_valid()
    {
        Assert.Null(new EngineOptions().Validate());
        Assert.Null(new CopyOptions().Validate());
        Assert.Null(new TargetConfig().Validate());
        Assert.Null(new TargetConfig { Read = Read.Isolated() }.Validate());
    }

    public static TheoryData<EngineOptions, MessageCode> BadEngineOptions => new()
    {
        { new EngineOptions { SharedChunk = 0 }, MessageCode.SharedChunkOutOfRange },
        { new EngineOptions { StallTimeout = TimeSpan.Zero }, MessageCode.StallTimeoutPositive },
        { new EngineOptions { Memory = new() { SharedRam = 0 } }, MessageCode.SharedRamPositive },
        { new EngineOptions { Memory = new() { ProcessRam = 0 } }, MessageCode.ProcessRamPositive },
        { new EngineOptions { Memory = new() { ExtraRam = -1 } }, MessageCode.ExtraRamNegative },
        { new EngineOptions { Memory = new() { KeepFreeRam = -1 } }, MessageCode.KeepFreeRamNegative },
        { new EngineOptions { Telemetry = new() { Interval = TimeSpan.Zero } }, MessageCode.TelemetryIntervalPositive },
        { new EngineOptions { Telemetry = new() { SpeedSamples = 0 } }, MessageCode.SpeedSamplesPositive },
    };

    [Theory]
    [MemberData(nameof(BadEngineOptions))]
    public void Impossible_engine_options_say_why_before_and_when_creating(EngineOptions options, MessageCode code)
    {
        Assert.Equal(code, options.Validate());
        var error = Assert.ThrowsAny<ArgumentException>(() => CopyEngine.Create(options));
        Assert.Equal(code, EngineErrors.MessageOf(error));
    }

    [Fact]
    public void A_preset_ignores_the_loose_memory_values()
    {
        // Con un preset, el engine resuelve la memoria para el equipo: los valores sueltos no se usan.
        var options = new EngineOptions { Memory = new() { Preset = MemoryPreset.Basic, ProcessRam = 0 } };
        Assert.Null(options.Validate());
    }

    [Fact]
    public async Task Impossible_copy_options_say_why_before_and_when_copying()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("a.bin", 1_000, seed: 1);
        await using var engine = CopyEngine.Create();
        var target = engine.AddTarget(dst.Path);
        foreach (var (options, code) in new (CopyOptions, MessageCode)[]
        {
            (new CopyOptions { Retries = -1 }, MessageCode.RetriesNegative),
            (new CopyOptions { RetryDelays = [TimeSpan.FromSeconds(-1)] }, MessageCode.RetryDelaysNegative),
            (new CopyOptions { Mode = CopyMode.Mirror, Move = new MoveOptions() }, MessageCode.MoveOnlyCopy),
        })
        {
            Assert.Equal(code, options.Validate());
            var error = Assert.Throws<ArgumentException>(() => engine.Copy([src.Path], [target], options));
            Assert.Equal(code, EngineErrors.MessageOf(error));
        }
    }

    [Fact]
    public async Task Impossible_target_configs_say_why_before_and_when_adding()
    {
        using var dst = new TempDir("dst");
        await using var engine = CopyEngine.Create();
        foreach (var (config, code) in new (TargetConfig, MessageCode)[]
        {
            (new TargetConfig { SmallFileLimit = 0 }, MessageCode.SmallFileLimitOutOfRange),
            (new TargetConfig { Read = Read.Shared(maxRam: 0) }, MessageCode.SharedMaxRamPositive),
            (new TargetConfig { Read = Read.Isolated(chunk: 0) }, MessageCode.IsolatedChunkOutOfRange),
            (new TargetConfig { Read = Read.Isolated(chunk: 2.MB(), maxRam: 1.MB()) }, MessageCode.IsolatedChunkTooBig),
            (new TargetConfig { Read = null! }, MessageCode.ReadRequired),
        })
        {
            Assert.Equal(code, config.Validate());
            var error = Assert.Throws<ArgumentException>(() => engine.AddTarget(dst.Path, config));
            Assert.Equal(code, EngineErrors.MessageOf(error));
        }
    }
}
