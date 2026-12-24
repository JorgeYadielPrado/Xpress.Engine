using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>Cómo se trata un disco: cuánto se le espera, sus carpetas y si está.</summary>
public sealed class DiskRulesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Asegurar 2 GB en una memoria lenta tarda minutos y no está colgada; un trozo de 2 MB, sí si pasa de medio minuto.
    [Fact]
    public void The_more_there_is_to_move_the_longer_it_gets()
    {
        var silence = TimeSpan.FromSeconds(30);
        Assert.Equal(silence, DeviceTimeLimit.LimitFor(silence, 0));
        Assert.Equal(TimeSpan.FromSeconds(34), DeviceTimeLimit.LimitFor(silence, 2L * 1024 * 1024));
        Assert.True(DeviceTimeLimit.LimitFor(silence, 2L * 1024 * 1024 * 1024) > TimeSpan.FromMinutes(60));
    }

    // Alguien borra la carpeta mientras se copia en ella: se crea otra vez.
    [Fact]
    public async Task A_folder_deleted_meanwhile_is_made_again()
    {
        using var dir = new TempDir();
        var source = dir.File("src/a.bin", 100);
        var writer = new DiskWriter(Platform.Current, Platform.Current);
        var folder = Path.Combine(dir.Path, "dst", "Show");
        for (var round = 0; round < 2; round++)
        {
            (await writer.CopyAsync(source, Path.Combine(folder, "a.bin"), 100, Ct)).Seal(DateTime.UtcNow);
            writer.Start(Path.Combine(folder, "b.bin"), 100, WriteMode.Buffered).Discard();
            Assert.True(File.Exists(Path.Combine(folder, "a.bin")));
            Directory.Delete(folder, recursive: true);
        }
    }

    // Una raíz que no deja mirar dentro está: no es un disco que se fue.
    [Fact]
    public void A_root_that_cannot_be_listed_is_there()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Se hace con permisos de Unix");
        using var dir = new TempDir();
        var root = Directory.CreateDirectory(Path.Combine(dir.Path, "root")).FullName;
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(root, UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.True(Disks.Presence.Responds(root));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Assert.False(Disks.Presence.Responds(Path.Combine(dir.Path, "no está")));
    }
}
