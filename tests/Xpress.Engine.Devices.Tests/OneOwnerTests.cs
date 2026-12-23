namespace Xpress.Engine.Devices.Tests;

/// <summary>Lo que se le pregunta al sistema tiene un solo dueño: si aparece en otra pieza, falla y dice en cuál.</summary>
public sealed class OneOwnerTests
{
    [Theory]
    [InlineData("Xpress.Engine.Copy.Next", "Platforms/IDiskSpace.cs", "Platforms/Windows/WindowsPlatform.cs")]
    [InlineData("Xpress.Engine.Devices", "Detection/VolumeSize.cs", "Platforms/Windows/WindowsVolumes.cs")]
    [InlineData("Xpress.Engine.Explorer")]
    [InlineData("Xpress.Engine.Observer")]
    public void Only_one_place_asks_how_much_space_is_left(string project, params string[] owners)
    {
        string[] questions = [".AvailableFreeSpace", ".TotalFreeSpace", ".TotalSize", "GetDiskFreeSpaceEx"];
        Assert.Equal(owners, Sources(project).Where(f => questions.Any(q => f.Text.Contains(q, StringComparison.Ordinal))).Select(f => f.Name).Order(StringComparer.Ordinal));
    }

    private static IEnumerable<(string Name, string Text)> Sources(string project)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "Xpress.Engine.slnx"))) dir = dir.Parent;
        var root = Path.Combine(dir.FullName, "src", project);
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(f => (Name: Path.GetRelativePath(root, f).Replace('\\', '/'), Path: f))
            .Where(f => !f.Name.StartsWith("obj/", StringComparison.Ordinal) && !f.Name.StartsWith("bin/", StringComparison.Ordinal))
            .Select(f => (f.Name, File.ReadAllText(f.Path)));
    }
}
