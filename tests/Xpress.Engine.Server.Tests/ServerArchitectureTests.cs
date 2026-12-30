using System.Text.RegularExpressions;

namespace Xpress.Engine.Server.Tests;

/// <summary>El código del servidor, para vigilar sus reglas.</summary>
internal static class Sources
{
    public static string Root { get; } = Find();

    public static IEnumerable<(string Name, string Text)> All { get; } = Directory.EnumerateFiles(Root, "*.cs", SearchOption.AllDirectories)
        .Select(f => (Name: Path.GetRelativePath(Root, f).Replace('\\', '/'), Text: File.ReadAllText(f)))
        .Where(f => !f.Name.StartsWith("obj/", StringComparison.Ordinal) && !f.Name.StartsWith("bin/", StringComparison.Ordinal)).ToList();

    private static string Find()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "Xpress.Engine.slnx")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir.FullName, "src", "Xpress.Engine.Server");
    }
}

/// <summary>Vertical de verdad: cada fichero resuelve lo suyo y ninguna función conoce a otra.</summary>
public sealed partial class ServerArchitectureTests
{
    /// <summary>Las que dicen algo: una llave sola o una línea en blanco no hacen más largo un fichero.</summary>
    private static int CodeLines(string text) => text.Split('\n').Count(line => line.Trim() is not ("" or "{" or "}"));

    [Fact]
    public void No_feature_uses_another()
    {
        var crossed = Sources.All.Where(f => !f.Name.EndsWith("Module.cs", StringComparison.Ordinal))   // él pone sus servicios
            .SelectMany(f => FeatureUse().Matches(f.Text).Select(m => (f.Name, Folder: $"Modules/{m.Groups[1].Value}/Features/{m.Groups[2].Value}/")))
            .Where(u => !u.Name.StartsWith(u.Folder, StringComparison.Ordinal));
        Assert.Empty(crossed);
    }

    [Fact]
    public void No_module_uses_another_and_the_base_knows_none()
    {
        var crossed = Sources.All.Where(f => f.Name.Contains('/'))   // los de la raíz los montan
            .SelectMany(f => ModuleUse().Matches(f.Text).Select(m => (f.Name, Folder: $"Modules/{m.Groups[1].Value}/")))
            .Where(u => !u.Name.StartsWith(u.Folder, StringComparison.Ordinal));
        Assert.Empty(crossed);
        Assert.Empty(Sources.All.Where(f => f.Name.StartsWith("Shared/", StringComparison.Ordinal) && f.Text.Contains("using Xpress.Engine.Copy", StringComparison.Ordinal)).Select(f => f.Name));
    }

    [Fact]
    public void Every_route_is_in_its_feature() =>
        Assert.Empty(Sources.All.Where(f => RouteUse().IsMatch(f.Text) && !FeatureFile().IsMatch(f.Name)).Select(f => f.Name));

    [Fact]
    public void One_route_per_file_and_no_file_grows()
    {
        Assert.Empty(Sources.All.Where(f => RouteUse().Count(f.Text) > 1).Select(f => f.Name));
        Assert.Empty(Sources.All.Where(f => CodeLines(f.Text) > 100).Select(f => f.Name));
    }

    [Fact]
    public void Every_route_is_found_by_itself_and_answers_with_a_result()
    {
        var routes = Sources.All.Where(f => RouteUse().IsMatch(f.Text)).ToList();
        Assert.NotEmpty(routes);
        Assert.Empty(routes.Where(f => !f.Text.Contains(": IEndpoint", StringComparison.Ordinal)).Select(f => f.Name));
        Assert.Equal(["Modules/Convert/Features/Drafts/WatchDrafts.cs", "Modules/Copy/Features/Given/ReadGiven.cs", "Modules/Copy/Features/Live/WatchLive.cs"],   // canales y un contenido, no respuestas
            routes.Where(f => !ResultUse().IsMatch(f.Text)).Select(f => f.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void No_route_catches_an_error_nor_answers_in_another_way() =>
        Assert.Empty(Sources.All.Where(f => RouteUse().IsMatch(f.Text) && CatchUse().IsMatch(f.Text)).Select(f => f.Name));

    [GeneratedRegex(@"Xpress\.Engine\.Server\.Modules\.(\w+)\.Features\.(\w+)")]
    private static partial Regex FeatureUse();

    [GeneratedRegex(@"Xpress\.Engine\.Server\.Modules\.(\w+)")]
    private static partial Regex ModuleUse();

    [GeneratedRegex(@"^Modules/\w+/Features/\w+/")]
    private static partial Regex FeatureFile();

    [GeneratedRegex(@"\.Map(Get|Post|Put|Patch|Delete)\(")]
    private static partial Regex RouteUse();

    [GeneratedRegex(@"Task<Result(<.+>)?> HandleAsync\(")]
    private static partial Regex ResultUse();

    [GeneratedRegex(@"\bcatch\b|\bResults\.|TypedResults\.(?!ServerSentEvents)")]
    private static partial Regex CatchUse();
}
