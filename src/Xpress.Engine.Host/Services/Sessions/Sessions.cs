using Xpress.Engine.Devices;

namespace Xpress.Engine.Host.Services;

/// <summary>
/// La copia sin terminar de la vez anterior (apagón, cierre) y las sesiones guardadas con nombre,
/// como las del Copier. El diario lo escribe el engine en <c>session.json</c>; al arrancar, el de la
/// vez anterior pasa a <c>recovery.json</c> hasta que el operador decide: continuar, guardarlo con
/// un nombre o descartarlo.
/// </summary>
internal sealed class Sessions
{
    private static readonly char[] Invalid = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];
    private readonly Lock _sync = new();

    public Sessions(string dataDir)
    {
        JournalPath = Path.Combine(dataDir, "session.json");
        RecoveryPath = Path.Combine(dataDir, "recovery.json");
        SavedDir = Path.Combine(dataDir, "sesiones");   // nombre de carpeta ya guardado en disco: no es un texto
    }

    /// <summary>El diario del engine de esta ejecución.</summary>
    public string JournalPath { get; }
    public string RecoveryPath { get; }
    public string SavedDir { get; }

    /// <summary>
    /// Antes de crear el engine: el diario que dejó la vez anterior pasa a ser lo que se puede
    /// recuperar. Si aún había otro sin decidir, ese se guarda con nombre: nunca se pierde nada.
    /// </summary>
    /// <para>El diario también trae las sesiones terminadas (lo entregado): no son «sin terminar» y
    /// no se preguntan, pero se guardan mientras su marca vale (<see cref="EngineOptions.SessionMarkerValidity"/>)
    /// para que un dispositivo que vuelve recupere su sesión con lo copiado (<see cref="SessionFinder"/>).</para>
    /// <param name="validity">Lo que vale la marca de una sesión (el ajuste; por defecto, el del engine).</param>
    public void TakePrevious(TimeSpan? validity = null)
    {
        var finishedValidity = validity ?? FinishedValidity;
        try
        {
            var journal = Read(JournalPath);
            var older = Read(RecoveryPath);
            if (older is { Unfinished: false } && DateTime.UtcNow - older.SavedUtc > finishedValidity)
            {
                File.Delete(RecoveryPath);   // sesiones terminadas cuya marca ya no vale: nada que reconocer
                older = null;
            }
            if (journal is null) { File.Delete(JournalPath); return; }
            if (older is { Unfinished: true })
            {
                Directory.CreateDirectory(SavedDir);
                var name = Unique(HostTexts.Format("UnfinishedSessionName", older.SavedUtc.ToLocalTime().ToString("yyyy-MM-dd h.mm tt", System.Globalization.CultureInfo.InvariantCulture)));
                File.Move(RecoveryPath, PathOf(name));
            }
            else if (older is not null)
            {
                // Terminadas de antes que esta vez no volvieron: se suman, para reconocerlas aún.
                var kept = older.Targets.Where(o => journal.Targets.All(t => t.SessionId != o.SessionId)).ToList();
                if (kept.Count > 0)
                {
                    (journal with { Targets = [.. journal.Targets, .. kept] }).Write(RecoveryPath);
                    File.Delete(JournalPath);
                    return;
                }
            }
            File.Move(JournalPath, RecoveryPath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Si no se puede mover, el engine lo sobrescribirá: no impide arrancar.
        }
    }

    /// <summary>
    /// Lee un diario con las raíces de sus celulares en su forma (<see cref="MtpRoots"/>): los escritos
    /// antes del arreglo las traen convertidas en una carpeta que no existe.
    /// </summary>
    private static JournalSession? Read(string path) => JournalSession.Read(path) is { } session ? MtpRoots.Repair(session) : null;

    /// <summary>Cuánto se recuerda una sesión terminada si no se dice otra cosa: lo que vale su marca por defecto.</summary>
    public static readonly TimeSpan FinishedValidity = new EngineOptions().SessionMarkerValidity;

    /// <summary>La copia de la vez anterior, con lo terminado (para <see cref="SessionFinder"/>).</summary>
    public JournalSession? Previous()
    {
        lock (_sync) return Read(RecoveryPath);
    }

    /// <summary>La copia sin terminar de la vez anterior, si queda algo por copiar (lo que se le pregunta al operador).</summary>
    public JournalSession? Recovery()
    {
        lock (_sync) return Read(RecoveryPath) is { Unfinished: true } r ? r : null;
    }

    public void DiscardRecovery()
    {
        lock (_sync) File.Delete(RecoveryPath);
    }

    /// <summary>Guarda lo pendiente de la vez anterior con un nombre. Devuelve el error (con código fijo) o null.</summary>
    public HostError? SaveRecovery(string? name, bool replace)
    {
        var error = Validate(ref name);
        if (error is not null) return error;
        lock (_sync)
        {
            if (Read(RecoveryPath) is not { Unfinished: true }) return HostTexts.Error("NoUnfinishedCopy");
            var path = PathOf(name!);
            if (File.Exists(path) && !replace) return HostTexts.Error("SessionNameExists");
            Directory.CreateDirectory(SavedDir);
            File.Move(RecoveryPath, path, overwrite: true);
            return null;
        }
    }

    public IReadOnlyList<(string Name, JournalSession Session)> Saved()
    {
        lock (_sync)
        {
            if (!Directory.Exists(SavedDir)) return [];
            return [.. Directory.EnumerateFiles(SavedDir, "*.json")
                .Select(f => (Name: Path.GetFileNameWithoutExtension(f), Session: Read(f)))
                .Where(s => s.Session is not null)
                .Select(s => (s.Name, s.Session!))
                .OrderByDescending(s => s.Item2.SavedUtc)];
        }
    }

    public JournalSession? Load(string name)
    {
        if (Validate(ref name!) is not null) return null;
        lock (_sync) return Read(PathOf(name));
    }

    public bool Delete(string name)
    {
        if (Validate(ref name!) is not null) return false;
        lock (_sync)
        {
            var path = PathOf(name);
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
    }

    private string PathOf(string name) => Path.Combine(SavedDir, name + ".json");

    private string Unique(string name)
    {
        var candidate = name;
        for (var i = 2; File.Exists(PathOf(candidate)); i++) candidate = $"{name} ({i})";
        return candidate;
    }

    /// <summary>Un nombre que sirve de nombre de fichero en Windows, macOS y Linux.</summary>
    private static HostError? Validate(ref string? name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return HostTexts.Error("SessionNeedName");
        if (name.Length > 80) return HostTexts.Error("SessionNameTooLong");
        if (name.IndexOfAny(Invalid) >= 0 || name.Any(char.IsControl))
            return HostTexts.Error("SessionNameBadChars");
        if (name.EndsWith('.') || name is "." or "..") return HostTexts.Error("SessionNameEndsInDot");
        return null;
    }
}
