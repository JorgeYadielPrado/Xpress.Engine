namespace Xpress.Engine.Host.Services;

// Ajustes por dispositivo: indexado, tipo elegido a mano, visibilidad y borrado.
internal sealed partial class Settings
{
    // Indexado por categoría, como la estructura: por defecto solo la raíz (el primer nivel visible).
    // Recorrer todo el dispositivo es una decisión manual.
    public string IndexDisk { get; set; } = "root";

    // Linux: montar solos los discos USB y las tarjetas que se enchufan sin montar (sin escritorio, o
    // con algunos, el sistema no lo hace). En los demás sistemas no hace nada.
    public bool AutoMount { get; set; } = true;
    public string IndexMemory { get; set; } = "root";
    public string IndexCell { get; set; } = "root";

    // Carpetas que no se indexan (ni lo de dentro), por tipo: las del sistema, que no son del usuario.
    // Vienen rellenas con las de serie y el usuario quita o añade. Entrar en ellas desde el explorador
    // sí las lee. (CellSkipFolders es un nombre nuevo: el ajuste anterior, solo «Android», no se arrastra.)
    public List<string> DiskSkipFolders { get; set; } = [.. DiskSkipDefault];
    public List<string> MemorySkipFolders { get; set; } = [.. MemorySkipDefault];
    public List<string> CellSkipFolders { get; set; } = [.. CellSkipDefault];

    /// <summary>
    /// Las de sistema de un disco, según el sistema de este equipo: las de la raíz del disco y las de la
    /// carpeta personal (en Windows el disco del sistema es su unidad; en Mac y Linux, la carpeta del usuario).
    /// </summary>
    public static readonly IReadOnlyList<string> DiskSkipDefault =
        OperatingSystem.IsWindows()
            ? ["Windows", "Program Files", "Program Files (x86)", "ProgramData", "$Recycle.Bin", "System Volume Information",
               "Recovery", "PerfLogs", "$WinREAgent", "AppData"]
        : OperatingSystem.IsMacOS()
            ? ["System", "Library", "Applications", "private", "usr", "bin", "sbin", "cores", "opt", "Volumes",
               ".Spotlight-V100", ".fseventsd", ".Trashes"]
            : ["proc", "sys", "dev", "run", "usr", "bin", "sbin", "lib", "lib64", "boot", "etc", "var", "snap",
               "tmp", "lost+found", ".cache", ".local"];

    /// <summary>Las que crean los sistemas en una memoria USB o una tarjeta.</summary>
    public static readonly IReadOnlyList<string> MemorySkipDefault =
        ["System Volume Information", "$RECYCLE.BIN", ".Trashes", ".Spotlight-V100", ".fseventsd", "LOST.DIR", "lost+found"];

    /// <summary>Las carpetas que trae de serie un Android (y las de apps habituales).</summary>
    public static readonly IReadOnlyList<string> CellSkipDefault =
    [
        "Android", "Alarms", "Audiobooks", "DCIM", "Documents", "Download", "Movies", "Music",
        "Notifications", "Pictures", "Podcasts", "Recordings", "Ringtones",
        "WhatsApp", "Telegram", "MIUI", "bluetooth",
    ];

    // Explorador virtual por tipo (navegar desde la memoria, sin releer ni mirar fuera). En los
    // celulares, encendido por defecto: hacen una sola operación a la vez.
    public bool VirtualDisk { get; set; }
    public bool VirtualMemory { get; set; }
    public bool VirtualCell { get; set; } = true;

    /// <summary>
    /// Cuándo se para al pausarlo un dispositivo por MTP (no escribe a mitad de fichero): «now», al
    /// momento (sigue en el mismo byte, pero el dispositivo queda ocupado mientras dura la pausa), o
    /// «file», al terminar el fichero en curso (tarda más en pararse, pero queda libre). Por defecto «now».
    /// </summary>
    public string MtpPause { get; set; } = "now";

    /// <summary>La pausa por defecto de un destino según su driver: el ajuste MTP si no escribe a mitad de fichero.</summary>
    public PauseAt PauseFor(ITargetDriver driver)
    {
        lock (_sync) return !driver.Capabilities.WritesAtOffset && MtpPause == "file" ? PauseAt.NextFile : PauseAt.Now;
    }

    /// <summary>¿Ese tipo de dispositivo se explora desde la memoria?</summary>
    public bool VirtualFor(string kind)
    {
        lock (_sync) return kind switch { "memory" => VirtualMemory, "cell" => VirtualCell, _ => VirtualDisk };
    }

    // Las carpetas que no se indexan tampoco se ven en el explorador (el ojo las enseña un momento).
    public bool HideSkipDisk { get; set; } = true;
    public bool HideSkipMemory { get; set; } = true;
    public bool HideSkipCell { get; set; } = true;

    /// <summary>¿El explorador oculta en ese tipo de dispositivo las carpetas que no se indexan?</summary>
    public bool HideSkipFor(string kind)
    {
        lock (_sync) return kind switch { "memory" => HideSkipMemory, "cell" => HideSkipCell, _ => HideSkipDisk };
    }

    /// <summary>Las carpetas que no se indexan en ese tipo de dispositivo.</summary>
    public IReadOnlyList<string> IndexSkipFor(string kind)
    {
        lock (_sync) return kind switch { "memory" => [.. MemorySkipFolders], "cell" => [.. CellSkipFolders], _ => [.. DiskSkipFolders] };
    }

    // Lo que manda la interfaz, limpio: sin barras ni espacios de más y sin repetidas.
    /// <summary>
    /// Añade (<paramref name="skip"/>) o quita carpetas de las que no se indexan en ese tipo, desde el
    /// explorador. Se guardan con «/»; no se repite una ni se añade la que ya está dentro de otra de la
    /// lista. Devuelve cuántas cambiaron.
    /// </summary>
    public int ChangeSkip(string kind, IEnumerable<string> paths, bool skip)
    {
        var wanted = CleanFolders(paths.Select(p => p.Replace('\\', '/')));
        lock (_sync)
        {
            var list = kind switch { "memory" => MemorySkipFolders, "cell" => CellSkipFolders, _ => DiskSkipFolders };
            var changed = 0;
            foreach (var path in wanted)
            {
                bool Covers(string f) => string.Equals(f.Replace('\\', '/'), path, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(f.Replace('\\', '/') + "/", StringComparison.OrdinalIgnoreCase);
                if (skip)
                {
                    if (list.Any(Covers)) continue;
                    list.Add(path);
                    changed++;
                }
                else changed += list.RemoveAll(f => string.Equals(f.Replace('\\', '/'), path, StringComparison.OrdinalIgnoreCase));
            }
            if (changed > 0) Save();
            return changed;
        }
    }

    private static List<string> CleanFolders(IEnumerable<string> folders) =>
        [.. folders.Select(f => f.Trim().Trim('/', '\\')).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];

    // Profundidad elegida a mano por dispositivo (Id del volumen); sin entrada, la de su categoría.
    public Dictionary<string, string> IndexDepths { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static IndexDepth ToIndexDepth(string? mode) => mode switch
    {
        "off" => IndexDepth.Off,
        "two" => IndexDepth.Two,
        "full" => IndexDepth.Full,
        _ => IndexDepth.Root,
    };

    private static string NormalizeIndex(string? mode) => mode is not null && IndexModes.Contains(mode) ? mode : "root";

    // Profundidad de la categoría, sin mirar la elegida a mano para el dispositivo.
    private string CategoryMode(string kind) => kind switch
    {
        "memory" => IndexMemory,
        "cell" => IndexCell,
        _ => IndexDisk,
    };

    /// <summary>Profundidad efectiva de un dispositivo: la suya si se eligió a mano; si no, la de su categoría.</summary>
    public IndexDepth IndexDepthFor(string id, string kind)
    {
        lock (_sync)
        {
            if (IndexDepths.TryGetValue(id, out var custom)) return ToIndexDepth(custom);
            return ToIndexDepth(CategoryMode(kind));
        }
    }

    /// <summary>Profundidad de la categoría del dispositivo, ignorando la elegida a mano para él.</summary>
    public IndexDepth CategoryDepthFor(string kind)
    {
        lock (_sync) return ToIndexDepth(CategoryMode(kind));
    }

    /// <summary>
    /// Fija la profundidad de esos dispositivos. <paramref name="mode"/> null quita el override y
    /// vuelve a la de su categoría. Si coincide con la de la categoría, tampoco se guarda.
    /// </summary>
    public void SetIndexDepth(IEnumerable<(string Id, string Kind)> devices, string? mode)
    {
        lock (_sync)
        {
            var wanted = mode is null ? null : NormalizeIndex(mode);
            foreach (var (id, kind) in devices)
            {
                var category = NormalizeIndex(CategoryMode(kind));
                if (wanted is null || wanted == category) IndexDepths.Remove(id);
                else IndexDepths[id] = wanted;
            }
            Save();
        }
    }

    // Tipo elegido a mano (clic derecho), por Id del volumen, como CustomDeviceType del Copier.
    public Dictionary<string, string> CustomKinds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // Visible o no (como «Ocultar» del Copier), por Id del volumen. Sin entrada: visible, salvo el del equipo.
    public Dictionary<string, bool> Visibility { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool VisibleFor(string id, bool isSystem)
    {
        lock (_sync) return Visibility.TryGetValue(id, out var visible) ? visible : !isSystem;
    }

    /// <summary>Muestra u oculta dispositivos (se recuerda al volver a conectarlos).</summary>
    public void SetVisible(IEnumerable<(string Id, bool IsSystem)> devices, bool visible)
    {
        lock (_sync)
        {
            foreach (var (id, isSystem) in devices)
                if (visible == !isSystem) Visibility.Remove(id); else Visibility[id] = visible;
            Save();
        }
    }

    // Se puede borrar desde el explorador, por Id del volumen. Sin entrada: sí, salvo en el del equipo.
    public Dictionary<string, bool> DeleteAllowed { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool CanDeleteFor(string id, bool isSystem)
    {
        lock (_sync) return DeleteAllowed.TryGetValue(id, out var allowed) ? allowed : !isSystem;
    }

    /// <summary>Deja o no borrar desde el explorador en esos dispositivos (se recuerda).</summary>
    public void SetCanDelete(IEnumerable<(string Id, bool IsSystem)> devices, bool allowed)
    {
        lock (_sync)
        {
            foreach (var (id, isSystem) in devices)
                if (allowed == !isSystem) DeleteAllowed.Remove(id); else DeleteAllowed[id] = allowed;
            Save();
        }
    }

    // Alias por Id del volumen: se enseña en lugar del nombre (Destinos, página en vivo, «Hoy»).
    public Dictionary<string, string> Aliases { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string? AliasFor(string id)
    {
        // En mayúsculas también los guardados antes de normalizar.
        lock (_sync) return Aliases.TryGetValue(id, out var alias) ? Target.NormalizeAlias(alias) : null;
    }

    /// <summary>Pone el alias de un dispositivo; null o vacío lo quita.</summary>
    public void SetAlias(string id, string? alias)
    {
        lock (_sync)
        {
            if (Target.NormalizeAlias(alias) is { } normalized) Aliases[id] = normalized; else Aliases.Remove(id);
            Save();
        }
    }

    public string? KindFor(string id)
    {
        lock (_sync) return CustomKinds.TryGetValue(id, out var kind) ? kind : null;
    }

    /// <summary>Fija el tipo de un dispositivo; null vuelve al detectado.</summary>
    public void SetKind(string id, string? kind)
    {
        lock (_sync)
        {
            if (kind is null) CustomKinds.Remove(id); else CustomKinds[id] = kind;
            Save();
        }
    }
}
