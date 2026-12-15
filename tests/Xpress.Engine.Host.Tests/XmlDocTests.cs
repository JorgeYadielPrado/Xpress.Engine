using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xpress.Engine.Copy;
using Xpress.Engine.Devices;
using Xpress.Engine.Host.Hosting;
using Xpress.Engine.Platform;

namespace Xpress.Engine.Host.Tests;

/// <summary>
/// IntelliSense bilingüe: los <c>///</c> del código están en español y salen en el paquete como
/// <c>lib/&lt;tfm&gt;/es/&lt;Ensamblado&gt;.xml</c>; el inglés, neutro, es una traducción mantenida a mano en
/// <c>docs/xmldoc/en/&lt;Ensamblado&gt;.xml</c> (como el <c>Strings.resx</c> inglés). Aquí se vigila que
/// todo miembro público documentado en español tenga su entrada inglesa con las mismas partes
/// (parámetros, excepciones…), que no queden entradas de miembros que ya no existen y que el inglés no
/// tenga texto en español.
/// </summary>
public sealed class XmlDocTests
{
    private static readonly Assembly[] Libraries =
    [
        typeof(CopyEngine).Assembly,
        typeof(DeviceInfo).Assembly,
        typeof(RecycleBin).Assembly,
        typeof(Xpress.Engine.Copy.Testing.TargetDriverContract).Assembly,
        typeof(XpressEngineHostOptions).Assembly,
    ];

    public static TheoryData<string> Assemblies => [.. Libraries.Select(a => a.GetName().Name!)];

    [Theory]
    [MemberData(nameof(Assemblies))]
    public void Every_public_member_documented_in_spanish_has_its_english_entry(string name)
    {
        var assembly = Libraries.Single(a => a.GetName().Name == name);
        var spanish = Members(Path.ChangeExtension(assembly.Location, ".xml"));
        var (visible, optional) = PublicIds(assembly);
        // El cálculo de ids por reflexión tiene que coincidir con el del compilador: todo lo público
        // escrito a mano está documentado (CS1591 es error), así que un id que no aparece en el XML
        // español es un id mal calculado, y el test dejaría de vigilar ese miembro.
        var unknown = visible.Where(id => !spanish.ContainsKey(id) && !optional.Contains(id)).Order(StringComparer.Ordinal).ToList();
        Assert.True(unknown.Count == 0, "Ids públicos que el XML español no tiene (¿cálculo del id?):\n" + string.Join("\n", unknown));

        var englishFile = Path.Combine(PublicApiTests.RepoRoot(), "docs", "xmldoc", "en", name + ".xml");
        Assert.True(File.Exists(englishFile), $"Falta la traducción inglesa: docs/xmldoc/en/{name}.xml.");
        var english = Members(englishFile);

        var required = spanish.Keys.Where(visible.Contains).ToHashSet(StringComparer.Ordinal);
        var missing = required.Where(id => !english.ContainsKey(id)).Order(StringComparer.Ordinal).ToList();
        var stale = english.Keys.Where(id => !required.Contains(id)).Order(StringComparer.Ordinal).ToList();
        var shape = required.Where(id => english.ContainsKey(id) && Shape(spanish[id]) != Shape(english[id]))
            .Order(StringComparer.Ordinal).ToList();
        var notEnglish = english.Where(e => LocalizationTests.LooksSpanish(Text(e.Value)))
            .Select(e => e.Key).Order(StringComparer.Ordinal).ToList();

        var problems = new List<string>();
        if (missing.Count > 0)
            problems.Add("Sin traducir (con su texto en español):\n" + string.Join("\n", missing.Select(id => $"  {id}\n    {spanish[id]}")));
        if (stale.Count > 0)
            problems.Add("Sobran (el miembro ya no existe o no es público):\n  " + string.Join("\n  ", stale));
        if (shape.Count > 0)
            problems.Add("Con otras partes que la española (param, typeparam, exception…):\n"
                + string.Join("\n", shape.Select(id => $"  {id}\n    es: {Shape(spanish[id])}\n    en: {Shape(english[id])}")));
        if (notEnglish.Count > 0)
            problems.Add("Con texto en español:\n  " + string.Join("\n  ", notEnglish));
        Assert.True(problems.Count == 0, $"docs/xmldoc/en/{name}.xml no cuadra con la documentación española.\n" + string.Join("\n", problems));
    }

    // Las entradas de un XML de documentación, por id.
    private static Dictionary<string, XElement> Members(string file) =>
        XDocument.Load(file).Root!.Element("members")!.Elements("member")
            .ToDictionary(m => (string)m.Attribute("name")!, StringComparer.Ordinal);

    // Las partes de una entrada: etiqueta y nombre o cref de cada hijo de primer nivel.
    private static string Shape(XElement member) => string.Join(" ", member.Elements()
        .Select(e => e.Name.LocalName + "[" + ((string?)e.Attribute("name") ?? (string?)e.Attribute("cref")) + "]")
        .Order(StringComparer.Ordinal));

    // El texto que lee una persona: sin los cref ni los nombres de código.
    private static string Text(XElement member) => string.Concat(member.DescendantNodes().OfType<XText>()
        .Where(t => t.Parent is not { Name.LocalName: "c" or "code" })
        .Select(t => t.Value + " "));

    // ---- Ids de documentación (formato del compilador de C#) por reflexión ----

    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>
    /// Los ids de todo lo público o protegido escrito a mano (sin lo que genera el compilador) y, aparte,
    /// los que pueden no tener entrada: el constructor implícito y las propiedades de un record posicional
    /// sin su <c>&lt;param&gt;</c>.
    /// </summary>
    internal static (HashSet<string> All, HashSet<string> Optional) PublicIds(Assembly assembly)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var optional = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in assembly.GetExportedTypes())
        {
            ids.Add("T:" + TypeName(type));
            if (typeof(Delegate).IsAssignableFrom(type)) continue;
            var record = IsRecord(type);
            var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            var positional = record
                ? constructors.Where(c => !IsCopyConstructor(c)).SelectMany(c => c.GetParameters()).Select(p => p.Name).ToHashSet()
                : [];
            foreach (var member in type.GetMembers(Declared))
            {
                if (member.IsDefined(typeof(CompilerGeneratedAttribute), false)) continue;
                switch (member)
                {
                    case ConstructorInfo c when Visible(c) && !c.IsStatic:
                        if (record && IsCopyConstructor(c)) break;
                        if (type.IsValueType && c.GetParameters().Length == 0) break;
                        var ctor = "M:" + TypeName(type) + ".#ctor" + Parameters(c);
                        ids.Add(ctor);
                        if (constructors.Count(k => !(record && IsCopyConstructor(k))) == 1 && c.GetParameters().Length == 0) optional.Add(ctor);
                        break;
                    case MethodInfo m when Visible(m) && (!m.IsSpecialName || m.Name.StartsWith("op_", StringComparison.Ordinal)):
                        var arity = m.IsGenericMethod ? "``" + m.GetGenericArguments().Length : "";
                        var conversion = m.Name is "op_Implicit" or "op_Explicit" ? "~" + Encode(m.ReturnType) : "";
                        ids.Add("M:" + TypeName(type) + "." + m.Name + arity + Parameters(m) + conversion);
                        break;
                    case PropertyInfo p when (p.GetMethod is { } g && Visible(g)) || (p.SetMethod is { } s && Visible(s)):
                        if (p.Name == "EqualityContract") break;
                        var property = "P:" + TypeName(type) + "." + p.Name + Parameters(p.GetIndexParameters());
                        ids.Add(property);
                        if (positional.Contains(p.Name)) optional.Add(property);
                        break;
                    case FieldInfo f when (f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly) && !f.IsSpecialName:
                        ids.Add("F:" + TypeName(type) + "." + f.Name);
                        break;
                    case EventInfo e when e.AddMethod is { } add && Visible(add):
                        ids.Add("E:" + TypeName(type) + "." + e.Name);
                        break;
                }
            }
        }
        return (ids, optional);
    }

    private static bool Visible(MethodBase m) => m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly;

    private static bool IsRecord(Type type) =>
        type.GetMethod("<Clone>$") is not null || type.GetMethod("PrintMembers", BindingFlags.NonPublic | BindingFlags.Instance) is not null;

    private static bool IsCopyConstructor(ConstructorInfo c) =>
        c.GetParameters() is [var only] && only.ParameterType == c.DeclaringType;

    private static string Parameters(MethodBase m) => Parameters(m.GetParameters());

    private static string Parameters(ParameterInfo[] parameters) =>
        parameters.Length == 0 ? "" : "(" + string.Join(",", parameters.Select(p => Encode(p.ParameterType))) + ")";

    // Nombre de un tipo declarado: Ns.Externo`1.Interno.
    private static string TypeName(Type type) =>
        type.IsNested ? TypeName(type.DeclaringType!) + "." + type.Name : (type.Namespace is { } ns ? ns + "." : "") + type.Name;

    // Un tipo usado en una firma: genéricos con llaves, `n / ``n para parámetros de tipo, @ para ref.
    private static string Encode(Type type)
    {
        if (type.IsByRef) return Encode(type.GetElementType()!) + "@";
        if (type.IsPointer) return Encode(type.GetElementType()!) + "*";
        if (type.IsArray)
            return Encode(type.GetElementType()!) + (type.IsSZArray ? "[]" : "[" + string.Join(",", Enumerable.Repeat("0:", type.GetArrayRank())) + "]");
        if (type.IsGenericParameter)
            return (type.DeclaringMethod is null ? "`" : "``") + type.GenericParameterPosition;
        if (!type.IsGenericType) return TypeName(type);
        var definition = type.GetGenericTypeDefinition();
        var name = TypeName(definition);
        var tick = name.LastIndexOf('`');
        return name[..tick] + "{" + string.Join(",", type.GetGenericArguments().Select(Encode)) + "}";
    }
}
