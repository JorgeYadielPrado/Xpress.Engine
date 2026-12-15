using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using Xpress.Engine.Copy;
using Xpress.Engine.Host.Hosting;
using Xpress.Engine.Host.Models;
using Xpress.Engine.Host.Services;

namespace Xpress.Engine.Host.Tests;

/// <summary>
/// Los textos del motor y de todas sus librerías salen de los recursos, en el idioma pedido: nunca un
/// literal en el código. Aquí se vigila todo <c>src/</c> (motor, Devices, Platform, Host y Server) y
/// los recursos del host. En la colección «host»: cambia el idioma del servidor y lo deja como estaba.
/// </summary>
[Collection("host")]
public sealed partial class LocalizationTests
{
    private static readonly CultureInfo English = CultureInfo.InvariantCulture;
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es");

    // Literales con letras en español que no son textos: nombres de carpeta ya guardados en disco.
    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "historial", "registro", "sesiones" };

    // Palabras que solo salen en un texto en español. Sin «no», «a», «red»…: también son inglés.
    // En minúsculas y comparadas tal cual: «DE» en un hexadecimal o «del» de una clase CSS no cuentan.
    private static readonly HashSet<string> SpanishWords = new(StringComparer.Ordinal)
    {
        "de", "la", "las", "los", "el", "se", "que", "una", "unos", "por", "para", "con", "sin", "ya", "hay",
        "está", "esta", "este", "eso", "esa", "ese", "fichero", "ficheros", "destino", "destinos", "origen",
        "carpeta", "carpetas", "copia", "copias", "copiado", "copiando", "borrado", "borrados", "ruta", "dispositivo",
        "dispositivos", "equipo", "sesión", "sesion", "lector", "esperando", "pausa", "desconocido", "desconocida",
        "marca", "identidad", "celular", "memoria", "disco", "todo", "nada", "puede", "pudo", "falló", "cancelado",
        "inicio", "leyendo", "escribiendo", "sellando", "creado", "terminado", "fondo", "reconexión", "planificador",
        "telemetría", "sonda", "abandonada", "pendiente", "pendientes", "quitado", "quitados", "conectado",
        "desconectado", "resumen", "ajustes", "guardadas", "actual", "elementos", "tirado", "teléfono",
    };

    [Fact]
    public void No_user_text_is_written_in_the_code_of_any_library()
    {
        var src = Path.Combine(RepoRoot(), "src");
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            var sep = Path.DirectorySeparatorChar;
            if (file.Contains($"{sep}obj{sep}", StringComparison.Ordinal) || file.Contains($"{sep}bin{sep}", StringComparison.Ordinal)) continue;
            var number = 0;
            foreach (var line in File.ReadLines(file))
            {
                number++;
                var code = line.TrimStart();
                if (code.StartsWith("//", StringComparison.Ordinal) || code.StartsWith('*')) continue;
                foreach (Match literal in Literal().Matches(line))
                {
                    var body = Interpolation().Replace(literal.Groups["body"].Value, " ");
                    if (Allowed.Contains(body) || !LooksSpanish(body)) continue;
                    offenders.Add($"{Path.GetRelativePath(src, file)}:{number}: {literal.Value}");
                }
            }
        }
        Assert.True(offenders.Count == 0, "Textos escritos a mano (van a Resources/Strings*.resx):\n" + string.Join('\n', offenders));
    }

    [Fact]
    public void Host_languages_have_the_same_keys_and_placeholders()
    {
        var english = Entries(English);
        var spanish = Entries(Spanish);
        Assert.NotEmpty(english);
        Assert.Equal(english.Keys.Order(StringComparer.Ordinal), spanish.Keys.Order(StringComparer.Ordinal));
        foreach (var (key, text) in english)
            Assert.True(Placeholders(text).SetEquals(Placeholders(spanish[key])), $"Marcadores distintos en {key}");
        // Cada plural tiene sus dos formas.
        foreach (var key in english.Keys.Where(k => k.EndsWith("_One", StringComparison.Ordinal)))
            Assert.True(english.ContainsKey(key[..^4] + "_Other"), $"Falta {key[..^4]}_Other");
    }

    [Fact]
    public void Every_key_the_host_asks_for_exists()
    {
        var english = Entries(English);
        var src = Path.Combine(RepoRoot(), "src");
        var missing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            foreach (Match m in KeyUse().Matches(text))
            {
                var key = m.Groups["key"].Value;
                var keys = m.Groups["kind"].Value == "Plural" ? [key + "_One", key + "_Other"] : new[] { key };
                missing.AddRange(keys.Where(k => !english.ContainsKey(k)).Select(k => $"{Path.GetFileName(file)}: {k}"));
            }
        }
        // Las que se arman con un valor: un texto por cada uno.
        missing.AddRange(Enum.GetNames<ReconnectHow>().Select(h => "Reconnect" + h).Where(k => !english.ContainsKey(k)));
        missing.AddRange(Enumerable.Range(0, 7).Select(d => "Day" + d).Where(k => !english.ContainsKey(k)));
        missing.AddRange(Enumerable.Range(1, 12).Select(m => "Month" + m).Where(k => !english.ContainsKey(k)));
        Assert.True(missing.Count == 0, "Claves sin texto: " + string.Join(", ", missing));
    }

    [Fact]
    public void Host_texts_follow_the_server_language_and_change_while_running()
    {
        var before = ServerCulture.Current;
        try
        {
            ServerCulture.Current = ServerCulture.Of("en");
            Assert.Equal("Everything paused", HostTexts.Get("NoteAllPaused"));
            Assert.Equal("Sent: song.mp3 to 2 targets", HostTexts.Plural("NoteCopyStarted", 2, "song.mp3", ""));
            var unknown = new Settings().Apply(new SettingsRequest(
                null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, Language: "xx"));
            Assert.Equal("Unknown language: xx", unknown?.Error);
            Assert.Equal("SettingsUnknownLanguage", unknown?.Code);

            ServerCulture.Current = ServerCulture.Of("es");
            Assert.Equal("Todo en pausa", HostTexts.Get("NoteAllPaused"));
            // El mismo error en español: otro texto, el mismo código.
            Assert.Equal("SettingsUnknownLanguage", new Settings().Apply(new SettingsRequest(
                null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, Language: "xx"))?.Code);
            Assert.Equal("Tirado: song.mp3 a 1 destino", HostTexts.Plural("NoteCopyStarted", 1, "song.mp3", ""));
        }
        finally
        {
            ServerCulture.Current = before;
        }
    }

    [Fact]
    public void Errors_carry_a_fixed_code_that_does_not_depend_on_the_language()
    {
        var before = ServerCulture.Current;
        try
        {
            foreach (var language in ServerCulture.Languages)
            {
                ServerCulture.Current = ServerCulture.Of(language);
                var peer = Services.Network.PeerHttp.Describe(new TaskCanceledException(), "PC");
                Assert.Equal("PeerNotResponding", peer.Code);
                Assert.Contains("PC", peer.Error);

                var thrown = HostTexts.Exception(m => new InvalidOperationException(m), "PeerIsSelf");
                Assert.IsType<InvalidOperationException>(thrown);
                Assert.Equal("PeerIsSelf", HostError.From(thrown).Code);
                Assert.Equal(HostTexts.Get("PeerIsSelf"), HostError.From(thrown).Error);

                // Un error del engine lleva su código del engine.
                var engine = EngineErrors.Reason(m => new IOException(m), ReasonCode.PhoneNoResponse);
                Assert.Equal(nameof(ReasonCode.PhoneNoResponse), HostError.From(engine).Code);
            }
            // Un error del sistema no es nuestro: sin código.
            Assert.Null(HostError.From(new IOException("disk")).Code);
        }
        finally
        {
            ServerCulture.Current = before;
        }
    }

    /// <summary>La interfaz de escritorio decide por el código: nunca busca palabras dentro de un error.</summary>
    [Fact]
    public void The_desktop_ui_never_decides_by_the_text_of_an_error()
    {
        var src = Path.Combine(RepoRoot(), "samples", "Xpress.Engine.Desktop", "app", "src");
        if (!Directory.Exists(src)) return;
        var bad = new List<string>();
        foreach (var file in Directory.EnumerateFiles(src, "*.ts*", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
                if (System.Text.RegularExpressions.Regex.IsMatch(lines[i], @"(?i)(error|message|why|reason)\w*\??\.(includes|startsWith|endsWith|indexOf|match)\("))
                    bad.Add($"{Path.GetRelativePath(src, file)}:{i + 1}");
        }
        Assert.True(bad.Count == 0, "La UI compara textos de error (usar el código): " + string.Join(", ", bad));
    }

    [Fact]
    public void Unknown_language_falls_back_to_spanish()
    {
        Assert.Equal("es", ServerCulture.Of(null).Name);
        Assert.Equal("es", ServerCulture.Of("xx").Name);
        Assert.Equal("en", ServerCulture.Of("EN").Name);
        Assert.Equal("es", new Settings().Language);
    }

    internal static bool LooksSpanish(string text) =>
        SpanishLetters().IsMatch(text) || Word().Matches(text).Any(w => SpanishWords.Contains(w.Value));

    private static Dictionary<string, string> Entries(CultureInfo culture)
    {
        var manager = new ResourceManager("Xpress.Engine.Host.Resources.Strings", typeof(HostTexts).Assembly);
        var set = manager.GetResourceSet(culture, createIfNotExists: true, tryParents: false)
            ?? throw new InvalidOperationException($"No hay recursos para {culture.Name}.");
        return set.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!, StringComparer.Ordinal);
    }

    private static HashSet<string> Placeholders(string text) => [.. Placeholder().Matches(text).Select(m => m.Value)];

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Xpress.Engine.slnx"))) return dir.FullName;
        throw new InvalidOperationException("No se encuentra la raíz del repositorio.");
    }

    // Un literal de C# en una línea ("…", $"…", @"…"), con su contenido.
    [GeneratedRegex(@"(?:\$@|@\$|\$|@)?""(?<body>(?:[^""\\\r\n]|\\.)*)""")]
    private static partial Regex Literal();

    // Lo que va entre llaves en un literal interpolado (código, no texto).
    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex Interpolation();

    [GeneratedRegex("[áéíóúñÁÉÍÓÚÑ¿¡«»]")]
    private static partial Regex SpanishLetters();

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex Word();

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"HostTexts\.(?<kind>Get|Format|Plural)\(""(?<key>\w+)""\s*[,)]")]
    private static partial Regex KeyUse();
}
