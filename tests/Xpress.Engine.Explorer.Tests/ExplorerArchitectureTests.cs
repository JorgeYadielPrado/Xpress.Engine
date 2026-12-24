using System.Reflection;
using System.Text.RegularExpressions;
using Xpress.Engine.Copy;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Las reglas del diseño: el explorador usa el motor solo por su API, y el motor no sabe que existe.</summary>
public sealed partial class ExplorerArchitectureTests
{
    private static IEnumerable<(string Name, string Text)> Sources(string project)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "Xpress.Engine.slnx")))
        {
            dir = dir.Parent;
        }

        var root = Path.Combine(dir.FullName, "src", project);
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(f => (Name: Path.GetRelativePath(root, f).Replace('\\', '/'), Text: f))
            .Where(f => !f.Name.StartsWith("obj/", StringComparison.Ordinal) && !f.Name.StartsWith("bin/", StringComparison.Ordinal))
            .Select(f => (f.Name, File.ReadAllText(f.Text)));
    }

    /// <summary>Las que dicen algo: una llave sola o una línea en blanco no hacen más largo un fichero.</summary>
    private static int CodeLines(string text) => text.Split('\n').Count(line => line.Trim() is not ("" or "{" or "}"));

    [Fact]
    public void Only_the_api_of_the_engine_is_used()
    {
        // Lo de dentro del motor está en espacios de nombres por debajo del suyo.
        var inner = Sources("Xpress.Engine.Explorer").Where(f => InnerNamespace().IsMatch(f.Text)).Select(f => f.Name);
        Assert.Empty(inner);
        Assert.DoesNotContain(typeof(CopyEngine).Assembly.GetReferencedAssemblies(), a => a.Name!.Contains("Explorer", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_the_copies_folder_and_the_entry_know_the_engine()
    {
        var others = Sources("Xpress.Engine.Explorer").Where(f => !f.Name.StartsWith("Copies/", StringComparison.Ordinal) && f.Name != "FileExplorer.cs"
            && EngineUse().IsMatch(f.Text)).Select(f => f.Name);
        Assert.Empty(others);
    }

    [Fact]
    public void Only_devices_touch_the_disk_and_no_file_grows_too_much()
    {
        var sources = Sources("Xpress.Engine.Explorer").ToList();
        Assert.NotEmpty(sources);
        Assert.Empty(sources.Where(f => !f.Name.StartsWith("Devices/", StringComparison.Ordinal) && DiskUse().IsMatch(f.Text)).Select(f => f.Name));
        Assert.Empty(sources.Where(f => CodeLines(f.Text) > 250 || !RecycleBin(f.Name) && f.Text.Contains("partial class", StringComparison.Ordinal)).Select(f => f.Name));
        Assert.Empty(typeof(FileExplorer).Assembly.GetTypes().Where(t => t.IsClass && t.GetMethod("<Clone>$") is null)
            .Where(t => t.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Any(c => c.GetParameters().Length > 5)).Select(t => t.Name));
    }

    [Fact]
    public void Only_file_path_splits_and_joins_paths()
    {
        // El sistema no sabe partir una dirección («mtp://…»): «Path» solo vale en un disco de este equipo.
        var others = Sources("Xpress.Engine.Explorer").Where(f => f.Name != "FilePath.cs" && !RecycleBin(f.Name) && !f.Name.StartsWith("Devices/Local", StringComparison.Ordinal) && PathUse().IsMatch(f.Text)).Select(f => f.Name);
        Assert.Empty(others);
    }

    // Las papeleras llaman al sistema (LibraryImport pide «partial») y solo valen en un disco de este equipo.
    private static bool RecycleBin(string name) => name.StartsWith("Devices/RecycleBins/", StringComparison.Ordinal);

    [GeneratedRegex(@"(?<!\w)Path\.(Combine|Join|GetDirectoryName|GetFileName|GetFullPath|GetRelativePath|GetPathRoot)\(")]
    private static partial Regex PathUse();

    [GeneratedRegex(@"Xpress\.Engine\.Copy\.\w")]
    private static partial Regex InnerNamespace();

    [GeneratedRegex(@"\b(CopyEngine|CopyTarget)\b")]
    private static partial Regex EngineUse();

    [GeneratedRegex(@"\b(File|Directory|FileInfo|DirectoryInfo|DriveInfo)(\.|\()")]
    private static partial Regex DiskUse();
}
