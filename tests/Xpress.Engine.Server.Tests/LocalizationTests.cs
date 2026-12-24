using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Xpress.Engine.Server.Tests;

/// <summary>
/// Los textos del motor y de todas sus librerías salen de los recursos, en el idioma pedido: nunca un literal en el código.
/// Aquí se vigila todo <c>src/</c>, porque el servidor es el único que las junta a todas.
/// </summary>
public sealed partial class LocalizationTests
{
    private static readonly string _src = Path.GetDirectoryName(Sources.Root)!;

    // Literales que parecen español y no son textos: nombres de carpeta ya guardados en disco, y códigos de idioma (portugués y alemán).
    private static readonly HashSet<string> _allowed = new(StringComparer.Ordinal) { "historial", "registro", "sesiones", "por", "de" };

    // Palabras que solo salen en un texto en español. Sin «no», «a», «red»…: también son inglés.
    // En minúsculas y comparadas tal cual: «DE» en un hexadecimal o «del» de una clase CSS no cuentan.
    private static readonly HashSet<string> _spanishWords = new(StringComparer.Ordinal)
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
        var offenders = new List<string>();
        foreach (var file in Files("*.cs"))
        {
            var number = 0;
            foreach (var line in File.ReadLines(file))
            {
                number++;
                var code = line.TrimStart();
                if (code.StartsWith("//", StringComparison.Ordinal) || code.StartsWith('*'))
                {
                    continue;
                }

                foreach (Match literal in Literal().Matches(line))
                {
                    var body = Interpolation().Replace(literal.Groups["body"].Value, " ");
                    if (_allowed.Contains(body) || !LooksSpanish(body))
                    {
                        continue;
                    }

                    offenders.Add($"{Path.GetRelativePath(_src, file)}:{number}: {literal.Value}");
                }
            }
        }
        Assert.True(offenders.Count == 0, "Textos escritos a mano (van a Resources/Strings*.resx):\n" + string.Join('\n', offenders));
    }

    [Fact]
    public void Every_library_has_the_same_keys_and_placeholders_in_both_languages()
    {
        var neutral = Files("*.resx").Where(f => !f.EndsWith(".es.resx", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(neutral);
        foreach (var file in neutral)
        {
            var (english, spanish) = (Entries(file), Entries(Path.ChangeExtension(file, ".es.resx")));
            Assert.Equal(english.Keys.Order(StringComparer.Ordinal), spanish.Keys.Order(StringComparer.Ordinal));
            foreach (var (key, text) in english)
            {
                Assert.True(Placeholders(text).SetEquals(Placeholders(spanish[key])), $"Marcadores distintos en {key} ({Path.GetRelativePath(_src, file)})");
            }
        }
    }

    /// <summary>La interfaz de escritorio decide por el código: nunca busca palabras dentro de un error.</summary>
    [Fact]
    public void The_desktop_ui_never_decides_by_the_text_of_an_error()
    {
        var ui = Path.Combine(_src, "..", "samples", "Xpress.Engine.Desktop", "app", "src");
        var bad = Directory.EnumerateFiles(ui, "*.ts*", SearchOption.AllDirectories)
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (Where: $"{Path.GetFileName(f)}:{i + 1}", line)))
            .Where(l => ByText().IsMatch(l.line)).Select(l => l.Where);
        Assert.Empty(bad);
    }

    private static bool LooksSpanish(string text) => SpanishLetters().IsMatch(text) || Word().Matches(text).Any(w => _spanishWords.Contains(w.Value));

    private static IEnumerable<string> Files(string pattern)
    {
        var sep = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(_src, pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{sep}obj{sep}", StringComparison.Ordinal) && !f.Contains($"{sep}bin{sep}", StringComparison.Ordinal));
    }

    private static Dictionary<string, string> Entries(string resx) =>
        XDocument.Load(resx).Root!.Elements("data").ToDictionary(d => d.Attribute("name")!.Value, d => d.Element("value")!.Value, StringComparer.Ordinal);

    private static HashSet<string> Placeholders(string text) => [.. Placeholder().Matches(text).Select(m => m.Value)];

    // Un literal de C# en una línea ("…", $"…", @"…"), con su contenido.
    [GeneratedRegex(@"(?:\$@|@\$|\$|@)?""(?<body>(?:[^""\\\r\n]|\\.)*)""")]
    private static partial Regex Literal();

    // Lo que va entre llaves en un literal interpolado (código, no texto).
    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex Interpolation();

    [GeneratedRegex("[áéíóúñÁÉÍÓÚÑ¿¡«»]")]
    private static partial Regex SpanishLetters();

    // Sin lo que es una función de otro lenguaje: el «sin(» de un filtro de FFmpeg es un seno.
    [GeneratedRegex(@"\p{L}+(?![\p{L}(])")]
    private static partial Regex Word();

    [GeneratedRegex(@"\{\d+[^}]*\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"(?i)(error|message|why|reason)\w*\??\.(includes|startsWith|endsWith|indexOf|match)\(")]
    private static partial Regex ByText();
}
