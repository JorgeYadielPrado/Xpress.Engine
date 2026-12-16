using System.Text.Json;
using Preset = Xpress.Engine.Copy.MemoryPreset;

namespace Xpress.Engine.Host.Services;

/// <summary>
/// Ajustes de la app, guardados en disco. La estructura va por categoría de dispositivo, como en el
/// Copier: Discos y red, Memorias y Celulares, cada una con su modo.
/// </summary>
internal sealed partial class Settings
{
    public static readonly string[] Modes = ["preserve", "keepFolder", "onlyFiles", "customFolder", "noStructure", "topFolder"];

    /// <summary>Modos de indexado del explorador: no, solo la raíz, dos niveles o todo.</summary>
    public static readonly string[] IndexModes = ["off", "root", "two", "full"];

    /// <summary>Cómo reparte la memoria el lector compartido: acotada (Copier) o con adelantamiento.</summary>
    public static readonly string[] MemoryModes = ["bounded", "throughput"];

    /// <summary>Qué se hace con el origen al mover: a la papelera o borrado directo.</summary>
    public static readonly string[] MoveRemovals = ["recycle", "delete"];

    private readonly Lock _sync = new();

    // Por defecto, como el Copier: discos con Estructura, memorias con Carpetas, celulares con Carpeta personalizada.
    public string DiskStructure { get; set; } = "preserve";
    public string MemoryStructure { get; set; } = "keepFolder";
    public string CellStructure { get; set; } = "customFolder";
    public string CustomFolder { get; set; } = "Xpress_Copy";

    // Soltar en el explorador: por defecto como un explorador (un fichero es un fichero, una carpeta
    // es una carpeta). Activado por categoría, se usa su estructura dentro de la carpeta abierta.
    public bool ExplorerStructureDisk { get; set; }
    public bool ExplorerStructureMemory { get; set; }
    public bool ExplorerStructureCell { get; set; }
    public bool AddDateToCustomFolder { get; set; }

    // Escritura sin búfer por tipo de dispositivo. Por defecto, como el Copier: sin búfer en los
    // discos internos (y el de arranque) y en los de red; con búfer en externos, memorias y celulares.
    public bool UnbufferedInternal { get; set; } = true;
    public bool UnbufferedNetwork { get; set; } = true;
    public bool UnbufferedExternal { get; set; }
    public bool UnbufferedMemory { get; set; }

    // Al mover, el origen va a la papelera por defecto: se puede recuperar. «delete» lo borra sin más.
    public string MoveRemoval { get; set; } = "recycle";

    // El idioma del servidor y del engine (ServerCulture.Languages). Por defecto, español: el de la app.
    public string Language { get; set; } = "es";

    // XPRESS_ENGINE_SETTINGS permite usar otro fichero (pruebas con un servidor aparte).
    private static string FilePath => Environment.GetEnvironmentVariable("XPRESS_ENGINE_SETTINGS") is { Length: > 0 } custom
        ? custom
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Xpress Engine", "settings.json");

    /// <summary>Carpeta de datos de la app (ajustes, diario de la sesión y sesiones guardadas).</summary>
    public static string DataDir => Path.GetDirectoryName(Path.GetFullPath(FilePath))!;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new Settings();
                // La carpeta por defecto era «Xpress_Suite»: quien la tenía sin cambiar pasa a la nueva.
                if (loaded.CustomFolder == "Xpress_Suite") loaded.CustomFolder = "Xpress_Copy";
                if (loaded.MtpPause is not ("now" or "file")) loaded.MtpPause = "now";
                // El nivel lo define el engine: un nombre roto cae en Básico y el preset manda.
                if (!MemoryPresets.TryParse(loaded.MemoryPreset, out _))
                    loaded.MemoryPreset = MemoryPresets.Name(Preset.Basic);
                if (loaded.ApplyPreset(MemoryPresets.Parse(loaded.MemoryPreset)))
                    loaded.Save();
                return loaded;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // Un fichero de ajustes roto no impide arrancar: se usan los de fábrica.
        }
        return new Settings();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Si no se puede guardar, los ajustes siguen valiendo mientras la app esté abierta.
        }
    }

    public SettingsView View(CopyEngine? engine = null)
    {
        lock (_sync)
            return new(
                DiskStructure, MemoryStructure, CellStructure, CustomFolder, AddDateToCustomFolder, CustomFolderToday: CustomFolderName(),
                UnbufferedInternal, UnbufferedNetwork, UnbufferedExternal, UnbufferedMemory, LimitRam, ProcessRamMb, ExtraRamMb, FreeRamGb,
                SharedRamMb, MemoryMode, MemoryPreset,
                // Los tres niveles y su reparto para este equipo los da el engine, no el cliente.
                Memory: MemoryCatalog(engine),
                IndexDisk, IndexMemory, IndexCell, VirtualDisk, VirtualMemory, VirtualCell,
                HideSkipDisk, HideSkipMemory, HideSkipCell,
                IndexDiskSkip: DiskSkipFolders, IndexMemorySkip: MemorySkipFolders, IndexCellSkip: CellSkipFolders,
                IndexDiskSkipDefault: DiskSkipDefault, IndexMemorySkipDefault: MemorySkipDefault, IndexCellSkipDefault: CellSkipDefault,
                ExplorerStructureDisk, ExplorerStructureMemory, ExplorerStructureCell,
                MoveRemoval, Language, AutoMount,
                CopyEmptyFiles, SharedChunkMb, BlockMemory, SessionValidityHours, WatchFolders, RecordOutsideDeletes, RecordOutsideCopies,
                SmallFiles, SmallFileLimitKb, VerifySize, AutoRequeueNoRoom, MtpPause,
                // Lo que vale al reiniciar: si el engine en marcha tiene otro valor, la app lo avisa.
                CopyRestartRequired: CopyRestartRequired(engine));
    }


    /// <summary>Aplica un cambio. Devuelve el error (texto y código fijo) o null si todo fue bien.</summary>
    public HostError? Apply(SettingsRequest r)
    {
        foreach (var mode in new[] { r.DiskStructure, r.MemoryStructure, r.CellStructure })
            if (mode is not null && !Modes.Contains(mode)) return HostTexts.Error("SettingsUnknownStructure", mode);
        foreach (var mode in new[] { r.IndexDisk, r.IndexMemory, r.IndexCell })
            if (mode is not null && !IndexModes.Contains(mode)) return HostTexts.Error("UnknownIndexMode", mode);
        if (r.MemoryMode is not null && !MemoryModes.Contains(r.MemoryMode))
            return HostTexts.Error("SettingsUnknownMemoryMode", r.MemoryMode);
        if (r.MemoryPreset is not null && !MemoryPresets.TryParse(r.MemoryPreset, out _))
            return HostTexts.Error("SettingsUnknownMemoryPreset", r.MemoryPreset);
        if (r.MoveRemoval is not null && !MoveRemovals.Contains(r.MoveRemoval))
            return HostTexts.Error("SettingsUnknownMoveRemoval", r.MoveRemoval);
        if (r.Language is not null && !Hosting.ServerCulture.Languages.Contains(r.Language, StringComparer.OrdinalIgnoreCase))
            return HostTexts.Error("SettingsUnknownLanguage", r.Language);
        if (ValidateCopy(r) is { } copyError) return copyError;
        if (r.CustomFolder is { } custom)
        {
            try { _ = Structure.Custom(custom); }
            catch (ArgumentException) { return HostTexts.Error("SettingsBadCustomFolder"); }
        }

        lock (_sync)
        {
            if (r.DiskStructure is not null) DiskStructure = r.DiskStructure;
            if (r.MemoryStructure is not null) MemoryStructure = r.MemoryStructure;
            if (r.CellStructure is not null) CellStructure = r.CellStructure;
            if (r.CustomFolder is not null) CustomFolder = r.CustomFolder.Trim();
            if (r.AddDateToCustomFolder is { } date) AddDateToCustomFolder = date;
            if (r.UnbufferedInternal is { } ui) UnbufferedInternal = ui;
            if (r.UnbufferedNetwork is { } un) UnbufferedNetwork = un;
            if (r.UnbufferedExternal is { } ue) UnbufferedExternal = ue;
            if (r.UnbufferedMemory is { } um) UnbufferedMemory = um;
            if (r.LimitRam is { } lr) LimitRam = lr;
            if (r.ProcessRamMb is { } pm) ProcessRamMb = Math.Clamp(pm, 256, 4096);
            if (r.ExtraRamMb is { } em) ExtraRamMb = Math.Clamp(em, 0, 1024);
            if (r.FreeRamGb is { } fg) FreeRamGb = Math.Clamp(fg, 0, 8);
            if (r.SharedRamMb is { } sr) SharedRamMb = Math.Clamp(sr, 0, MaxSharedRamMb);
            if (r.MemoryMode is not null) MemoryMode = r.MemoryMode;
            if (r.MemoryPreset is not null) MemoryPreset = r.MemoryPreset;
            if (r.IndexDisk is not null) IndexDisk = NormalizeIndex(r.IndexDisk);
            if (r.IndexMemory is not null) IndexMemory = NormalizeIndex(r.IndexMemory);
            if (r.IndexCell is not null) IndexCell = NormalizeIndex(r.IndexCell);
            if (r.VirtualDisk is { } vd) VirtualDisk = vd;
            if (r.VirtualMemory is { } vm) VirtualMemory = vm;
            if (r.VirtualCell is { } vc) VirtualCell = vc;
            if (r.MtpPause is "now" or "file") MtpPause = r.MtpPause;
            if (r.HideSkipDisk is { } hd) HideSkipDisk = hd;
            if (r.HideSkipMemory is { } hm) HideSkipMemory = hm;
            if (r.HideSkipCell is { } hc) HideSkipCell = hc;
            if (r.IndexDiskSkip is not null) DiskSkipFolders = CleanFolders(r.IndexDiskSkip);
            if (r.IndexMemorySkip is not null) MemorySkipFolders = CleanFolders(r.IndexMemorySkip);
            if (r.IndexCellSkip is not null) CellSkipFolders = CleanFolders(r.IndexCellSkip);
            if (r.ExplorerStructureDisk is { } ed) ExplorerStructureDisk = ed;
            if (r.ExplorerStructureMemory is { } em2) ExplorerStructureMemory = em2;
            if (r.ExplorerStructureCell is { } ec) ExplorerStructureCell = ec;
            if (r.MoveRemoval is not null) MoveRemoval = r.MoveRemoval;
            if (r.Language is not null) Language = r.Language.ToLowerInvariant();
            if (r.AutoMount is { } am) AutoMount = am;
            ApplyCopy(r);
            // El preset manda: Básico e Intermedio aplican lo que resuelve el engine para este equipo.
            ApplyPreset(MemoryPresets.Parse(MemoryPreset));
            Save();
        }
        return null;
    }

}
