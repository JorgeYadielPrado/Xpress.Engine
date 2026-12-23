using System.Diagnostics;

namespace Xpress.Engine.Copy.Next.Tests;

/// <summary>Una imagen exFAT montada en una carpeta temporal.</summary>
internal sealed class ExFatDisk(TempDir home) : IAsyncDisposable
{
    public string Root { get; } = Path.Combine(home.Path, "disk");

    public static async Task<ExFatDisk> CreateAsync()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Es cosa de macOS con exFAT");
        var home = new TempDir("exfat");
        var disk = new ExFatDisk(home);
        var image = Path.Combine(home.Path, "disk.dmg");
        Directory.CreateDirectory(disk.Root);
        await RunAsync("create", "-size", "64m", "-fs", "ExFAT", "-volname", "XPACCENT", "-o", image);
        await RunAsync("attach", image, "-nobrowse", "-mountpoint", disk.Root);
        return disk;
    }

    public string File(string relative, byte[]? content = null)
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, content ?? [1, 2, 3]);
        return path;
    }

    /// <summary>Lo que hay en una carpeta, con el nombre que da el disco y sin lo oculto del sistema.</summary>
    public List<string> Listed(string folder) =>
        [.. Directory.EnumerateFileSystemEntries(Path.Combine(Root, folder)).Where(e => !Path.GetFileName(e).StartsWith('.'))];

    private static async Task RunAsync(params string[] args)
    {
        using var process = Process.Start(new ProcessStartInfo("hdiutil", args) { RedirectStandardError = true, RedirectStandardOutput = true })!;
        var (output, error) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, $"hdiutil {args[0]}: {await output}{await error}");
    }

    public async ValueTask DisposeAsync()
    {
        await RunAsync("detach", Root, "-force");
        home.Dispose();
    }
}
