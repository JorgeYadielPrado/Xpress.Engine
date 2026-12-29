using System.Reflection;
using System.Runtime.CompilerServices;
using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Tests.Architecture;

/// <summary>
/// Las reglas del diseño, comprobadas, para no depender de acordarse. Primero se
/// prueba que cada regla detecta su infracción; después, que el motor no tiene ninguna.
/// </summary>
public sealed class ArchitectureTests
{
    [Fact]
    public void The_engine_follows_every_source_rule()
    {
        var violations = SourceRules.Check(EngineSources()).ToList();
        Assert.True(violations.Count == 0, string.Join('\n', violations));
    }

    /// <summary>El tamaño se vigila en todas las librerías, no solo en la de copiar.</summary>
    [Fact]
    public void No_file_of_any_library_grows_too_much()
    {
        var tooLong = SourcesIn(Path.Combine(RepoRoot(), "src"))
            .Where(f => SourceRules.CodeLines(f) > SourceRules.MaxLines)
            .Select(f => $"{f.Path}: {SourceRules.CodeLines(f)} líneas (máximo {SourceRules.MaxLines}).")
            .ToList();
        Assert.True(tooLong.Count == 0, string.Join('\n', tooLong));
    }

    [Fact]
    public void No_class_has_more_than_five_dependencies()
    {
        var engine = typeof(Coordinator).Assembly;
        var heavy = engine.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && t.GetCustomAttribute<CompilerGeneratedAttribute>() is null)
            .Where(t => !typeof(IMessage).IsAssignableFrom(t) && !typeof(IEffect).IsAssignableFrom(t))
            .Where(t => t.GetMethod("<Clone>$") is null)   // los record son datos, no servicios
            .SelectMany(t => t.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(c => c.GetParameters().Length > 5)
                .Select(c => $"{t.Name}({c.GetParameters().Length})"))
            .ToList();
        Assert.True(heavy.Count == 0, "Demasiadas dependencias: " + string.Join(", ", heavy));
    }

    private static string Lines(int count) => string.Concat(Enumerable.Repeat(";\n", count));

    [Fact]
    public void Each_rule_catches_its_violation()
    {
        var bad = new SourceFile[]
        {
            new("Core/Big.cs", "partial class Big {}\n" + Lines(SourceRules.MaxLines)),
            new("CopyEngine.cs", Lines(SourceRules.MaxFacadeLines + 1)),
            new("Features/Transfers/TransferRules.cs", "class TransferRules { void A() { lock (x) {} File.Exists(\"a\"); } }"),
            new("Features/Transfers/TransferState.cs", "internal sealed class TransferTable {}"),
            new("Features/Transfers/TransferMessages.cs", "internal sealed record TransferEnded(long Id) : IFact;"),
            new("Features/Jobs/JobRules.cs", "class JobRules { void On(TransferEnded e, TransferTable t) {} }"),
            new("Features/Planning/PlanningFeature.cs", "class PlanningFeature { void R(Routes r) => r.Fact<ChangeStarted>(x); }"),
            new("Features/Pipeline/SmallFileWorker.cs", "class SmallFileWorker { bool W = OperatingSystem.IsWindows(); }"),
            new("Features/Move/MoveWorker.cs", "class MoveWorker { void D() => Platform.Current.DeleteFile(\"a\"); }"),
            new("Features/Retry/RetryWorker.cs", "class RetryWorker { bool A(string p) => Directory.Exists(p); long B(string p) => new FileInfo(p).Length; }"),
            new("Devices/Disk/DiskFiles.cs", "class DiskFiles { bool A(string p) => Directory.Exists(p); }"),
            new("Platforms/MacOS/MacPlatform.cs", "class MacPlatform { [DllImport(\"libc\")] static extern int fsync(int fd); }"),
        };
        var found = SourceRules.Check(bad).ToList();

        Assert.Contains(found, v => v.StartsWith("Core/Big.cs", StringComparison.Ordinal) && v.Contains("partial", StringComparison.Ordinal));
        Assert.Contains(found, v => v.StartsWith("Core/Big.cs", StringComparison.Ordinal) && v.Contains("líneas", StringComparison.Ordinal));
        Assert.Contains(found, v => v.StartsWith("CopyEngine.cs:", StringComparison.Ordinal));
        Assert.Contains(found, v => v.Contains("TransferRules.cs", StringComparison.Ordinal) && v.Contains("'lock'", StringComparison.Ordinal));
        Assert.Contains(found, v => v.Contains("TransferRules.cs", StringComparison.Ordinal) && v.Contains("'File.'", StringComparison.Ordinal));
        // Jobs puede usar el hecho de Transfers, pero no su estado.
        Assert.Contains(found, v => v.Contains("JobRules.cs", StringComparison.Ordinal) && v.Contains("'TransferTable'", StringComparison.Ordinal));
        Assert.DoesNotContain(found, v => v.Contains("'TransferEnded'", StringComparison.Ordinal));
        // Lo del sistema se recibe, no se coge de un global.
        Assert.Contains(found, v => v.Contains("MoveWorker.cs", StringComparison.Ordinal) && v.Contains("'Platform.Current'", StringComparison.Ordinal));
        // Un disco solo se toca por su interfaz.
        Assert.Contains(found, v => v.Contains("RetryWorker.cs", StringComparison.Ordinal) && v.Contains("IDevice", StringComparison.Ordinal));
        Assert.DoesNotContain(found, v => v.StartsWith("Devices/", StringComparison.Ordinal));
        // Una regla con dueño no se reparte.
        Assert.Contains(found, v => v.Contains("PlanningFeature.cs", StringComparison.Ordinal) && v.Contains("'ChangeStarted'", StringComparison.Ordinal));
        // Lo de un sistema solo dentro de Platforms/.
        Assert.Contains(found, v => v.Contains("SmallFileWorker.cs", StringComparison.Ordinal) && v.Contains("'OperatingSystem.Is'", StringComparison.Ordinal));
        Assert.DoesNotContain(found, v => v.StartsWith("Platforms/", StringComparison.Ordinal));
    }

    [Fact]
    public void Comments_and_texts_do_not_count_as_code()
    {
        var file = new SourceFile("Features/A/ARules.cs", "// lock (x) y Task en un comentario\nclass ARules { string s = \"File.Exists\"; }");
        Assert.Empty(SourceRules.Check([file]));
    }

    internal static IReadOnlyList<SourceFile> EngineSources() => SourcesIn(Path.Combine(RepoRoot(), "src", "Xpress.Engine.Copy"));

    private static List<SourceFile> SourcesIn(string root)
    {
        var sep = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{sep}obj{sep}", StringComparison.Ordinal) && !f.Contains($"{sep}bin{sep}", StringComparison.Ordinal))
            .Select(f => new SourceFile(Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f)))
            .ToList();
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Xpress.Engine.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Xpress.Engine.slnx not found");
    }
}
