using System.Text.RegularExpressions;

namespace Xpress.Engine.Server.Next.Tests;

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
        while (!File.Exists(Path.Combine(dir!.FullName, "Xpress.Engine.slnx"))) dir = dir.Parent;
        return Path.Combine(dir.FullName, "src", "Xpress.Engine.Server.Next");
    }
}

/// <summary>Vertical de verdad: cada fichero resuelve lo suyo y ninguna función conoce a otra.</summary>
public sealed partial class ServerArchitectureTests
{
    [Fact]
    public void No_feature_uses_another()
    {
        var crossed = Sources.All.Where(f => f.Name.Contains('/'))
            .SelectMany(f => FeatureUse().Matches(f.Text).Select(m => (f.Name, Feature: m.Groups[1].Value)))
            .Where(u => u.Feature is not ("Shared" or "Resources") && u.Feature != u.Name.Split('/')[0]);
        Assert.Empty(crossed);
    }

    [Fact]
    public void One_route_per_file_and_no_file_grows()
    {
        Assert.Empty(Sources.All.Where(f => f.Name != "ServerApp.cs" && RouteUse().Count(f.Text) > 1).Select(f => f.Name));
        Assert.Empty(Sources.All.Where(f => f.Text.Count(c => c == '\n') > 100).Select(f => f.Name));
    }

    [Fact]
    public void Only_the_error_handler_turns_an_error_into_an_answer() =>
        Assert.Empty(Sources.All.Where(f => f.Name != "Shared/ErrorHandler.cs" && CatchUse().IsMatch(f.Text)).Select(f => f.Name));

    [GeneratedRegex(@"Xpress\.Engine\.Server\.Next\.(\w+)")]
    private static partial Regex FeatureUse();

    [GeneratedRegex(@"\.Map(Get|Post|Put|Patch|Delete)\(")]
    private static partial Regex RouteUse();

    [GeneratedRegex(@"\bcatch\b|TypedResults\.(BadRequest|NotFound|Conflict|Problem)")]
    private static partial Regex CatchUse();
}
