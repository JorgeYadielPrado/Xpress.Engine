using System.Text.RegularExpressions;

namespace Xpress.Engine.Devices.Tests;

/// <summary>
/// Cada regla tiene un solo dueño y los demás le preguntan: si aparece escrita en otra pieza, falla y dice en cuál. Lo de <c>Devices</c> que
/// repite al motor se va al conectarlo al nuevo (hoy usa el viejo).
/// </summary>
public sealed partial class OneOwnerTests
{
    private static readonly string[] Projects = ["Copy.Next", "Devices", "Explorer", "Observer"];

    [Theory]
    [InlineData("cuánto espacio queda", @"\.(AvailableFreeSpace|TotalFreeSpace|TotalSize)\b|GetDiskFreeSpaceEx",
        "Copy.Next/Platforms/IDiskSpace.cs", "Copy.Next/Platforms/Windows/WindowsPlatform.cs",
        "Devices/Detection/VolumeSize.cs", "Devices/Platforms/Windows/WindowsVolumes.cs")]
    [InlineData("qué es un parcial", @"""\.xpart", "Copy.Next/Contract/PartNames.cs", "Devices/Phones/MtpTargetDriver.cs")]
    [InlineData("cuál es la marca de sesión", @"""\.xpress-session", "Copy.Next/Contract/Paths.cs", "Devices/Phones/MtpTargetDriver.cs")]
    [InlineData("qué es un «._» de macOS", @"""\._", "Explorer/FilePath.cs")]
    [InlineData("qué atributos ocultan", @"FileAttributes\.System\b", "Copy.Next/Contract/Paths.cs")]
    // EmptyFolders pregunta otra cosa: qué restos no cuentan para dar una carpeta por vacía, también en Windows.
    [InlineData("qué nombre oculta", @"StartsWith\('\.'\)", "Copy.Next/Contract/Paths.cs", "Explorer/Changes/EmptyFolders.cs")]
    [InlineData("qué está dentro de qué", @"\+ Path\.DirectorySeparatorChar, (StringComparison|Paths\.Comparison)|\[root\.Length\]")]
    [InlineData("qué es una dirección", @"Contains\(""://""", "Copy.Next/Devices/DevicePath.cs", "Devices/Detection/DevicePaths.cs")]
    public void Each_rule_is_written_only_by_its_owner(string rule, string written, params string[] owners)
    {
        var found = Projects.SelectMany(Sources).Where(f => Regex.IsMatch(f.Code, written)).Select(f => f.Name).Order(StringComparer.Ordinal).ToList();
        Assert.True(owners.SequenceEqual(found), $"«{rule}» está en: {string.Join(", ", found)}. Solo debe estar en: {string.Join(", ", owners)}");
    }

    private static IEnumerable<(string Name, string Code)> Sources(string project)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "Xpress.Engine.slnx"))) dir = dir.Parent;
        var root = Path.Combine(dir.FullName, "src", $"Xpress.Engine.{project}");
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(f => (Name: Path.GetRelativePath(root, f).Replace('\\', '/'), Path: f))
            .Where(f => !f.Name.StartsWith("obj/", StringComparison.Ordinal) && !f.Name.StartsWith("bin/", StringComparison.Ordinal))
            .Select(f => ($"{project}/{f.Name}", Comment().Replace(File.ReadAllText(f.Path), "")));
    }

    [GeneratedRegex(@"^\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex Comment();
}
