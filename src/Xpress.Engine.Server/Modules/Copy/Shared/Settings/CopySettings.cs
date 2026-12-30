using System.Globalization;
using Xpress.Engine.Copy;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Settings;

/// <summary>Los ajustes de copiar, por grupos. Lo que vale cada uno lo comprueba el motor.</summary>
internal sealed record CopySettings
{
    public GeneralSettings General { get; init; } = new();

    public FileSettings Files { get; init; } = new();

    public StructureSettings Structure { get; init; } = new();

    public UnbufferedSettings Unbuffered { get; init; } = new();

    public DeviceSettings Devices { get; init; } = new();

    public MemorySettings Memory { get; init; } = new();

    public ExplorerSettings Explorer { get; init; } = new();

    private CultureInfo Culture => CultureInfo.GetCultureInfo(General.Language == TextLanguage.En ? "en" : "es");

    private TimeSpan? PauseLimit => General.PauseMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null;

    private MemoryProfile Profile => MemoryPresets.Resolve(Memory.ToOptions(), MemoryPresets.MachineRam(), Files.SharedChunk);

    /// <summary>Con qué se crea el motor.</summary>
    public EngineOptions ForEngine() => new()
    {
        Culture = Culture,
        CopyEmptyFiles = Files.CopyEmptyFiles,
        SharedChunk = Files.SharedChunk,
        SessionMarkerValidity = TimeSpan.FromHours(General.SessionHours),
        KeepAwake = General.KeepAwake,
        PauseLimit = PauseLimit,
        Memory = Memory.ToOptions(),
    };

    /// <summary>Con qué se añade una carpeta como destino.</summary>
    public TargetConfig ForTarget() => new()
    {
        SmallFiles = Files.SmallFiles,
        SmallFileLimit = Files.SmallFileLimit,
        AutoRequeueNoRoom = Files.AutoRequeueNoRoom,
        KeepNoRoom = Files.KeepNoRoom,
    };

    /// <summary>Con qué se añade un dispositivo: las memorias y los celulares, por su cuenta; los discos comparten lector.</summary>
    public TargetConfig ForDevice(DeviceKind kind) => ForTarget() with
    {
        Read = kind is DeviceKind.Memory or DeviceKind.Phone ? ReadMode.Isolated : ReadMode.Shared,
        WriteMode = Unbuffered.On(kind) ? WriteMode.Unbuffered : WriteMode.Buffered,
    };

    /// <summary>
    /// Con qué se pega en un disco que no es un destino. No se deja en él la marca de sesión: pegar no escribe nada que no se pidió.
    /// </summary>
    /// <param name="kind">Null, no es un dispositivo conocido.</param>
    public TargetConfig ForPasting(DeviceKind? kind) => (kind is { } known ? ForDevice(known) : ForTarget()) with { SessionMarker = false, AutoRequeueNoRoom = false, KeepNoRoom = true };

    /// <summary>Lanza si el motor no los acepta.</summary>
    public void Check()
    {
        ForEngine();
        Structure.Check();
        if (Enum.GetValues<DeviceKind>().Any(kind => !ForDevice(kind).CanWrite(ForDevice(kind).WriteMode, Files.SharedChunk)))
        {
            throw Texts.Error(m => new ArgumentException(m), TextKey.UnbufferedChunkAlignment);
        }
    }

    /// <summary>Lo que se puede cambiar mientras copia.</summary>
    public async Task ApplyAsync(CopyEngine engine)
    {
        engine.Culture = Culture;
        engine.SetPauseLimit(PauseLimit);
        await engine.Memory.ApplyAsync(Profile);
        await ApplyNoRoomAsync(engine);
    }

    /// <summary>Lo que no cabe, en los destinos que ya hay. En los de pegar (sin marca) no: siguen como <see cref="ForPasting"/>.</summary>
    public async Task ApplyNoRoomAsync(CopyEngine engine)
    {
        foreach (var target in await engine.TargetsAsync())
        {
            if (await target.ConfigAsync() is { SessionMarker: true })
            {
                target.SetNoRoom(Files.KeepNoRoom, Files.AutoRequeueNoRoom);
            }
        }
    }

    /// <summary>Si hay algo que solo vale al arrancar y no es lo que había entonces.</summary>
    public bool NeedsRestart(CopySettings atStart) => OnlyAtStart != atStart.OnlyAtStart;

    private (ushort, bool, bool, int, BlockMemory, long, bool, bool, bool) OnlyAtStart =>
        (General.SessionHours, General.KeepAwake, Files.CopyEmptyFiles, Files.SharedChunk, Memory.Blocks, Profile.SharedRam,
            Explorer.WatchOutside, Explorer.RecordOutsideDeletes, Explorer.RecordOutsideCopies);
}
