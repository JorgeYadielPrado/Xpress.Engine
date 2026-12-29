using System.Text.RegularExpressions;

namespace Xpress.Engine.Copy.Tests.Architecture;

/// <summary>Un fichero de código: su ruta relativa a la raíz del motor (con '/') y su texto.</summary>
internal sealed record SourceFile(string Path, string Text)
{
    /// <summary>La feature a la que pertenece (<c>Features/&lt;X&gt;/…</c>), o null.</summary>
    public string? Feature => Path.StartsWith("Features/", StringComparison.Ordinal) && Path.Count(c => c == '/') >= 2
        ? Path.Split('/')[1]
        : null;

    public bool IsMessages => Path.EndsWith("Messages.cs", StringComparison.Ordinal);

    /// <summary>
    /// Código que corre en el turno del coordinador: reglas, estado y el cableado de la feature. Es puro:
    /// ni E/S, ni esperas, ni candados. La E/S solo va en los trabajadores (<c>*Worker.cs</c>).
    /// </summary>
    public bool IsRules => Path.EndsWith("Rules.cs", StringComparison.Ordinal)
        || Path.EndsWith("State.cs", StringComparison.Ordinal)
        || Path.EndsWith("Turns.cs", StringComparison.Ordinal)
        || Path.EndsWith("Feature.cs", StringComparison.Ordinal);
}

/// <summary>
/// Las reglas de diseño del motor que se pueden comprobar leyendo el código. Devuelven las infracciones con su sitio.
/// </summary>
internal static partial class SourceRules
{
    public const int MaxLines = 400;

    /// <summary>
    /// Justo: la entrada del motor creció de 96 a 296 líneas sin que saltara nada. Si no cabe, lo nuevo va en su pieza; esto no
    /// se sube.
    /// </summary>
    public const int MaxFacadeLines = 180;

    /// <summary>Las que dicen algo: una llave sola o una línea en blanco no hacen más largo un fichero.</summary>
    public static int CodeLines(SourceFile file) => file.Text.Split('\n').Count(line => line.Trim() is not ("" or "{" or "}"));

    /// <summary>Ficheros que pueden usar <c>lock</c>, con su porqué. Todo lo demás es del coordinador.</summary>
    public static readonly IReadOnlyDictionary<string, string> LockAllowed = new Dictionary<string, string>
    {
    };

    /// <summary>
    /// Hechos que traen una regla consigo: solo reaccionan a ellos sus dueños. Si otra feature los necesita, casi
    /// siempre es que la regla se está repitiendo; si no, se apunta aquí con su porqué.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> Owners = new Dictionary<string, string[]>
    {
        // Mientras otro toca un destino: Pause no lo deja empezar y AlreadyThere no da nada por copiado.
        ["ChangeStarted"] = ["Pause", "AlreadyThere"],
        // Y al acabar, además, NoRoom mira si quedó sitio.
        ["ChangeEnded"] = ["Pause", "AlreadyThere", "NoRoom"],
        // Lo que borró o movió una tirada: la cuenta de lo entregado, la de la tirada, los avisos y el historial (que
        // anotan también lo que no era de la sesión). Los demás escuchan DeliveredChanged.
        ["TargetSynced"] = ["Inventory", "Jobs", "Notify", "History"],
    };

    /// <summary>
    /// Los únicos que miran en qué sistema corre el motor: quien lo monta y la comparación de rutas, que no cambia ni
    /// toca el disco.
    /// </summary>
    private static readonly string[] _platformReaders = ["Composition.cs", "Contract/Paths.cs"];

    /// <summary>
    /// Los únicos que abren ficheros fuera de <c>Devices/</c> y <c>Platforms/</c>: los que guardan lo del propio motor. Un
    /// aparato, como origen o como destino, solo se toca por <c>IDevice</c>.
    /// </summary>
    private static readonly string[] _ownFiles = ["Features/History/FileHistorySink.cs", "Contract/History.cs", "Contract/SavedSession.cs"];

    [GeneratedRegex(@"(?<![\w.])(File|Directory)\.|\bnew (FileInfo|DirectoryInfo)\(")]
    private static partial Regex TouchesADisk();

    private static readonly string[] _forbiddenInRules =
        ["await ", "async ", "lock (", "Task", "System.IO", "File.", "Directory.", "Thread", "TimeProvider", "GetUtcNow", "Channel"];

    /// <summary>Lo que solo puede aparecer en <c>Platforms/</c>: preguntar el sistema o llamar a sus API nativas.</summary>
    private static readonly string[] _platformOnly = ["OperatingSystem.Is", "DllImport", "LibraryImport", "Marshal."];

    public static IEnumerable<string> Check(IReadOnlyList<SourceFile> files)
    {
        foreach (var file in files)
        {
            var code = Code(file.Text);
            if (!file.Path.StartsWith("Platforms/", StringComparison.Ordinal))
            {
                foreach (var token in _platformOnly.Where(t => code.Contains(t, StringComparison.Ordinal)))
                {
                    yield return $"{file.Path}: usa '{token}'; lo de un sistema va en Platforms/<Sistema>/.";
                }
            }

            if (code.Contains("Platform.Current", StringComparison.Ordinal) && !_platformReaders.Contains(file.Path))
            {
                yield return $"{file.Path}: coge 'Platform.Current'; lo del sistema se recibe por el constructor.";
            }

            if (!file.Path.StartsWith("Devices/", StringComparison.Ordinal) && !file.Path.StartsWith("Platforms/", StringComparison.Ordinal)
                && !_ownFiles.Contains(file.Path) && TouchesADisk().Match(code) is { Success: true } touch)
            {
                yield return $"{file.Path}: usa '{touch.Value}'; un aparato solo se toca por IDevice.";
            }

            if (Partial().IsMatch(code))
            {
                yield return $"{file.Path}: usa 'partial'; una clase por responsabilidad, sin trocearla.";
            }

            var lines = CodeLines(file);
            // Lo que ve quien usa el motor solo valida y pide: si crece, es que se le está metiendo lógica.
            var max = file.Path is "CopyEngine.cs" || file.Path.StartsWith("Api/", StringComparison.Ordinal) ? MaxFacadeLines : MaxLines;
            if (lines > max)
            {
                yield return $"{file.Path}: {lines} líneas (máximo {max}).";
            }

            if (code.Contains("lock (", StringComparison.Ordinal) && !LockAllowed.ContainsKey(file.Path))
            {
                yield return $"{file.Path}: usa 'lock'; el estado es del coordinador (si es una pieza hoja, va en LockAllowed con su porqué).";
            }

            if (file.IsRules)
            {
                foreach (var token in _forbiddenInRules.Where(t => code.Contains(t, StringComparison.Ordinal)))
                {
                    yield return $"{file.Path}: las reglas son puras y usan '{token.Trim()}'.";
                }
            }
        }

        foreach (var file in files.Where(f => f.Feature is not null))
        {
            foreach (var (fact, owners) in Owners)
            {
                if (!owners.Contains(file.Feature) && Regex.IsMatch(Code(file.Text), $@"\b(Fact|Observe|On)<{fact}>"))
                {
                    yield return $"{file.Path}: reacciona a '{fact}', que es cosa de {string.Join(", ", owners)}; ¿se repite una regla?";
                }
            }
        }

        // Junto a la entrada del motor, solo quien lo monta: lo demás va en la carpeta de lo que hace.
        foreach (var file in files.Where(f => !f.Path.Contains('/') && f.Path is not ("CopyEngine.cs" or "Composition.cs")))
        {
            yield return $"{file.Path}: suelto en la raíz; va en su carpeta (Api/, Requests/, Features/<X>/…).";
        }

        // Una feature solo ve de otra sus comandos y hechos (*Messages.cs), nunca su estado ni sus trabajadores.
        var privateTypes = files
            .Where(f => f.Feature is not null && !f.IsMessages)
            .SelectMany(f => Declared().Matches(Code(f.Text)).Select(m => (f.Feature!, Name: m.Groups["name"].Value)))
            .Distinct()
            .ToList();
        foreach (var file in files.Where(f => f.Feature is not null))
        {
            var code = Code(file.Text);
            foreach (var (owner, name) in privateTypes.Where(p => p.Item1 != file.Feature))
            {
                if (Regex.IsMatch(code, $@"\b{Regex.Escape(name)}\b"))
                {
                    yield return $"{file.Path}: usa '{name}', que es de Features/{owner} y no está en sus mensajes.";
                }
            }
        }
    }

    /// <summary>El código sin comentarios ni textos entre comillas (lo que cuenta para las reglas).</summary>
    public static string Code(string text)
    {
        var noBlock = BlockComment().Replace(text, " ");
        var noLine = LineComment().Replace(noBlock, " ");
        return StringLiteral().Replace(noLine, "\"\"");
    }

    [GeneratedRegex(@"\bpartial\s+(class|record|struct|interface)\b")]
    private static partial Regex Partial();

    [GeneratedRegex(@"\b(class|record|struct|interface|enum)\s+(?<name>[A-Z]\w*)")]
    private static partial Regex Declared();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex BlockComment();

    [GeneratedRegex(@"//[^\n]*")]
    private static partial Regex LineComment();

    [GeneratedRegex(@"@?\$?""(?:[^""\\\n]|\\.)*""")]
    private static partial Regex StringLiteral();
}
