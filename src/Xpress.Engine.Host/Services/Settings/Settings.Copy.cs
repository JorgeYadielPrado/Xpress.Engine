namespace Xpress.Engine.Host.Services;

// Ajustes del engine que la app deja cambiar (Configuración › General). Los valores por defecto son
// los del engine. Los de EngineOptions se fijan al crear el engine (valen al reiniciar); los de
// TargetConfig, al dar de alta cada dispositivo (valen al conectarlo).
internal sealed partial class Settings
{
    /// <summary>Cómo copia un disco compartido los pequeños: «direct» (cada destino, como la suite) o «shared» (por el lector).</summary>
    public static readonly string[] SmallFileModes = ["direct", "shared"];

    /// <summary>Límites de «pequeño» que se ofrecen, en KB.</summary>
    public static readonly int[] SmallFileLimitsKb = [256, 512, 1024, 2048, 4096, 8192];

    /// <summary>Dónde viven los búferes de copia: «managed» (heap del runtime) o «native» (memoria nativa).</summary>
    public static readonly string[] BlockMemoryModes = ["managed", "native"];

    /// <summary>Trozos compartidos que se ofrecen, en MB.</summary>
    public static readonly int[] SharedChunksMb = [1, 2, 4, 7, 8, 16];

    /// <summary>Validez de la marca de sesión que se ofrece, en horas (de 1 h a 7 días).</summary>
    public static readonly int[] SessionValiditiesHours = [1, 6, 12, 24, 48, 72, 168];

    // EngineOptions (al reiniciar).
    public bool CopyEmptyFiles { get; set; }
    public int SharedChunkMb { get; set; } = 7;
    public string BlockMemory { get; set; } = "managed";
    public bool WatchFolders { get; set; } = true;
    public bool RecordOutsideDeletes { get; set; } = true;
    public bool RecordOutsideCopies { get; set; } = true;
    /// <summary>Cuánto vale la marca de sesión de un dispositivo: dentro, al volver recupera su sesión.</summary>
    public int SessionValidityHours { get; set; } = (int)new EngineOptions().SessionMarkerValidity.TotalHours;

    // TargetConfig (al conectar cada dispositivo).
    public string SmallFiles { get; set; } = "direct";
    public int SmallFileLimitKb { get; set; } = 1024;
    public bool VerifySize { get; set; } = true;
    public bool AutoRequeueNoRoom { get; set; } = true;

    /// <summary>Lo de la copia que va en la configuración de cada destino.</summary>
    public TargetConfig ApplyCopy(TargetConfig config)
    {
        lock (_sync)
            return config with
            {
                SmallFiles = SmallFiles == "shared" ? SmallFileCopy.Shared : SmallFileCopy.Direct,
                SmallFileLimit = SmallFileLimitKb * 1024L,
                Verify = VerifySize ? VerifyMode.Size : VerifyMode.None,
                AutoRequeueNoRoom = AutoRequeueNoRoom,
            };
    }

    /// <summary>Lo de la copia que va en las opciones del engine.</summary>
    public EngineOptions ApplyCopy(EngineOptions options)
    {
        lock (_sync)
            return options with
            {
                CopyEmptyFiles = CopyEmptyFiles,
                SharedChunk = SharedChunkMb * 1024L * 1024,
                Memory = options.Memory with { Blocks = ToBlockMemory(BlockMemory) },
                Explorer = options.Explorer with
                {
                    WatchFolders = WatchFolders,
                    RecordOutsideDeletes = RecordOutsideDeletes,
                    RecordOutsideCopies = RecordOutsideCopies,
                },
                SessionMarkerValidity = TimeSpan.FromHours(SessionValidityHours),
            };
    }

    /// <summary>¿Hay algo guardado que el engine en marcha aún no usa? Se arregla al reiniciar.</summary>
    private bool CopyRestartRequired(CopyEngine? engine) => engine is not null && (
        engine.Options.CopyEmptyFiles != CopyEmptyFiles
        || engine.Options.SharedChunk != SharedChunkMb * 1024L * 1024
        || engine.Options.Memory.Blocks != ToBlockMemory(BlockMemory)
        || engine.Options.Explorer.WatchFolders != WatchFolders
        || engine.Options.Explorer.RecordOutsideDeletes != RecordOutsideDeletes
        || engine.Options.Explorer.RecordOutsideCopies != RecordOutsideCopies
        || engine.Options.SessionMarkerValidity != TimeSpan.FromHours(SessionValidityHours));

    public static Xpress.Engine.Copy.BlockMemory ToBlockMemory(string? mode) =>
        mode == "native" ? Xpress.Engine.Copy.BlockMemory.Native : Xpress.Engine.Copy.BlockMemory.Managed;

    private HostError? ValidateCopy(SettingsRequest r)
    {
        if (r.SmallFiles is not null && !SmallFileModes.Contains(r.SmallFiles))
            return HostTexts.Error("SettingsUnknownSmallFiles", r.SmallFiles);
        if (r.SmallFileLimitKb is { } kb && !SmallFileLimitsKb.Contains(kb))
            return HostTexts.Error("SettingsBadSmallLimit", kb);
        if (r.BlockMemory is not null && !BlockMemoryModes.Contains(r.BlockMemory))
            return HostTexts.Error("SettingsUnknownBlockMemory", r.BlockMemory);
        if (r.SharedChunkMb is { } mb && !SharedChunksMb.Contains(mb))
            return HostTexts.Error("SettingsBadSharedChunk", mb);
        if (r.SessionValidityHours is { } h && !SessionValiditiesHours.Contains(h))
            return HostTexts.Error("SettingsBadSessionValidity", h);
        return null;
    }

    private void ApplyCopy(SettingsRequest r)
    {
        if (r.CopyEmptyFiles is { } empty) CopyEmptyFiles = empty;
        if (r.SharedChunkMb is { } chunk) SharedChunkMb = chunk;
        if (r.BlockMemory is not null) BlockMemory = r.BlockMemory;
        if (r.WatchFolders is { } watch) WatchFolders = watch;
        if (r.RecordOutsideDeletes is { } deletes) RecordOutsideDeletes = deletes;
        if (r.RecordOutsideCopies is { } copies) RecordOutsideCopies = copies;
        if (r.SessionValidityHours is { } validity) SessionValidityHours = validity;
        if (r.SmallFiles is not null) SmallFiles = r.SmallFiles;
        if (r.SmallFileLimitKb is { } limit) SmallFileLimitKb = limit;
        if (r.VerifySize is { } verify) VerifySize = verify;
        if (r.AutoRequeueNoRoom is { } requeue) AutoRequeueNoRoom = requeue;
    }
}
