using System.Reflection;
using System.Text;
using Xpress.Engine.Copy;
using Xpress.Engine.Devices;
using Xpress.Engine.Host.Hosting;
using Xpress.Engine.Platform;

namespace Xpress.Engine.Host.Tests;

/// <summary>
/// La API pública de cada librería está escrita en <c>api/&lt;Ensamblado&gt;.txt</c>: un tipo o
/// miembro por línea, ordenados. Si cambia, este test la reescribe y falla: el cambio se ve en el
/// diff y se revisa a propósito. También sirve de mapa de la API para quien la lee (persona o IA).
/// </summary>
public sealed class PublicApiTests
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
    public void Public_api_matches_the_written_baseline(string name)
    {
        var assembly = Libraries.Single(a => a.GetName().Name == name);
        var actual = Describe(assembly);
        var file = Path.Combine(RepoRoot(), "api", name + ".txt");
        var expected = File.Exists(file) ? File.ReadAllText(file).ReplaceLineEndings("\n") : "";
        if (actual == expected) return;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, actual);
        Assert.Fail($"La API pública de {name} cambió: se reescribió api/{name}.txt. Revisa el diff y, si el cambio es querido, vuelve a pasar el test.");
    }

    /// <summary>Una línea por tipo público y otra por cada miembro visible desde fuera.</summary>
    internal static string Describe(Assembly assembly)
    {
        var lines = new List<string>();
        foreach (var type in assembly.GetExportedTypes())
        {
            var typeName = Name(type);
            lines.Add(typeName + " : " + Kind(type));
            if (type.IsEnum)
            {
                foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
                    lines.Add($"{typeName}.{field.Name} = {Convert.ToInt64(field.GetRawConstantValue())}");
                continue;
            }
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var member in type.GetMembers(flags))
            {
                if (Line(type, member) is { } line) lines.Add(typeName + "." + line);
            }
        }
        lines.Sort(StringComparer.Ordinal);
        var text = new StringBuilder();
        foreach (var line in lines.Distinct()) text.Append(line).Append('\n');
        return text.ToString();
    }

    private static string Kind(Type type)
    {
        var bases = new List<string>();
        if (type.BaseType is { } b && b != typeof(object) && b != typeof(ValueType) && b != typeof(Enum)
            && b != typeof(MulticastDelegate)) bases.Add(Name(b));
        bases.AddRange(type.GetInterfaces()
            .Where(i => type.BaseType is null || !i.IsAssignableFrom(type.BaseType))
            .Where(i => !i.IsGenericType || i.GetGenericTypeDefinition() != typeof(IEquatable<>))
            .Select(Name).Order(StringComparer.Ordinal));
        var kind = type.IsInterface ? "interface"
            : type.IsEnum ? "enum"
            : typeof(Delegate).IsAssignableFrom(type) ? "delegate"
            : type.IsValueType ? (IsRecord(type) ? "record struct" : "struct")
            : type.IsAbstract && type.IsSealed ? "static class"
            : (type.IsAbstract ? "abstract " : type.IsSealed ? "sealed " : "") + (IsRecord(type) ? "record" : "class");
        return bases.Count == 0 ? kind : kind + " (" + string.Join(", ", bases) + ")";
    }

    private static bool IsRecord(Type type) =>
        type.GetMethod("<Clone>$") is not null || type.GetMethod("PrintMembers", BindingFlags.NonPublic | BindingFlags.Instance) is not null;

    private static string? Line(Type owner, MemberInfo member)
    {
        switch (member)
        {
            case ConstructorInfo c when Visible(c):
                return $".ctor({Parameters(c)})";
            case MethodInfo m when Visible(m) && !m.IsSpecialName && !Generated(m):
                var generic = m.IsGenericMethod ? "<" + string.Join(", ", m.GetGenericArguments().Select(a => a.Name)) + ">" : "";
                return $"{(m.IsStatic ? "static " : "")}{(m.IsAbstract && !owner.IsInterface ? "abstract " : "")}{m.Name}{generic}({Parameters(m)}) -> {Name(m.ReturnType)}{NullMark(Nulls.Create(m.ReturnParameter))}";
            case PropertyInfo p:
                var get = p.GetMethod is { } g && Visible(g);
                var set = p.SetMethod is { } s && Visible(s);
                if (!get && !set) return null;
                if (p.Name == "EqualityContract") return null;
                var init = set && p.SetMethod!.ReturnParameter.GetRequiredCustomModifiers().Any(t => t.Name == "IsExternalInit");
                var accessors = (get ? "get; " : "") + (set ? (init ? "init; " : "set; ") : "");
                var index = p.GetIndexParameters() is { Length: > 0 } ip ? "[" + string.Join(", ", ip.Select(x => Name(x.ParameterType))) + "]" : "";
                var isStatic = (p.GetMethod ?? p.SetMethod)!.IsStatic ? "static " : "";
                return $"{isStatic}{p.Name}{index} {{ {accessors}}} -> {Name(p.PropertyType)}{NullMark(Nulls.Create(p))}";
            case FieldInfo f when (f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly) && !f.IsSpecialName:
                return $"{(f.IsLiteral ? "const " : f.IsStatic ? "static " : "")}{(f.IsInitOnly ? "readonly " : "")}{f.Name} -> {Name(f.FieldType)}{NullMark(Nulls.Create(f))}";
            case EventInfo e when e.AddMethod is { } add && Visible(add):
                return $"event {e.Name} -> {Name(e.EventHandlerType!)}";
            case Type nested when nested.IsNestedPublic || nested.IsNestedFamily:
                return null; // los anidados salen como tipos exportados
            default:
                return null;
        }
    }

    private static readonly System.Reflection.NullabilityInfoContext Nulls = new();

    // Un tipo por referencia que admite null lleva «?», como en C# (los Nullable<T> ya lo llevan).
    private static string NullMark(System.Reflection.NullabilityInfo info) =>
        info.Type.IsValueType || info.ReadState != System.Reflection.NullabilityState.Nullable ? "" : "?";

    private static bool Visible(MethodBase m) => m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly;

    // Lo que el compilador genera en los records y que no es API escrita a mano.
    private static bool Generated(MethodInfo m) =>
        m.Name is "<Clone>$" or "PrintMembers" or "Deconstruct" && m.DeclaringType is { } t && IsRecord(t)
        || m.Name is "Equals" or "GetHashCode" or "ToString" && m.DeclaringType is { } r && IsRecord(r)
           && m.GetCustomAttributes().Any(a => a.GetType().Name == "CompilerGeneratedAttribute");

    private static string Parameters(MethodBase m) => string.Join(", ", m.GetParameters().Select(p =>
        (p.IsOut ? "out " : p.ParameterType.IsByRef ? "ref " : "")
        + Name(p.ParameterType.IsByRef ? p.ParameterType.GetElementType()! : p.ParameterType)
        + NullMark(Nulls.Create(p)) + " " + p.Name + (p.HasDefaultValue ? " = " + Default(p.DefaultValue) : "")));

    private static string Default(object? value) => value switch
    {
        null => "null",
        string s => "\"" + s + "\"",
        bool b => b ? "true" : "false",
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "",
    };

    private static readonly Dictionary<Type, string> Keywords = new()
    {
        [typeof(void)] = "void", [typeof(object)] = "object", [typeof(string)] = "string", [typeof(bool)] = "bool",
        [typeof(byte)] = "byte", [typeof(int)] = "int", [typeof(long)] = "long", [typeof(double)] = "double",
        [typeof(float)] = "float", [typeof(decimal)] = "decimal", [typeof(char)] = "char", [typeof(short)] = "short",
        [typeof(uint)] = "uint", [typeof(ulong)] = "ulong", [typeof(ushort)] = "ushort", [typeof(sbyte)] = "sbyte",
    };

    private static string Name(Type type)
    {
        if (Keywords.TryGetValue(type, out var keyword)) return keyword;
        if (type.IsGenericParameter) return type.Name;
        if (type.IsArray) return Name(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        if (Nullable.GetUnderlyingType(type) is { } inner) return Name(inner) + "?";
        var name = type.IsNested ? Name(type.DeclaringType!) + "." + type.Name : (type.Namespace is { } ns ? ns + "." : "") + type.Name;
        if (!type.IsGenericType) return name;
        var tick = name.IndexOf('`');
        if (tick >= 0) name = name[..tick];
        return name + "<" + string.Join(", ", type.GetGenericArguments().Select(Name)) + ">";
    }

    internal static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Xpress.Engine.slnx"))) return dir.FullName;
        throw new InvalidOperationException("No se encuentra la raíz del repositorio.");
    }
}
