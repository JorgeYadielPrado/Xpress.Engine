using System.Diagnostics;

namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>
/// Tirar del cable de verdad: un disco virtual (una imagen en macOS, un VHD en Windows) se va a la fuerza a mitad de copia y vuelve. Todo
/// queda copiado, sin fallidos, sin parciales y sin ningún fichero retenido. Solo con <c>XPRESS_REAL_DISCONNECT=1</c> (en Windows, como
/// administrador); lo pasa la CI.
/// </summary>
public sealed class RealDisconnectScenarios
{
    private static readonly TimeSpan _timeout = TimeSpan.FromMinutes(3);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory, InlineData(false), InlineData(true)]
    public async Task Pulling_the_cable_in_the_middle_loses_nothing_and_holds_no_file(bool isolated)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("XPRESS_REAL_DISCONNECT") == "1" && !OperatingSystem.IsLinux(), "Solo con XPRESS_REAL_DISCONNECT=1 en macOS o Windows.");
        using var src = new TempDir("src");
        for (var i = 0; i < 12; i++)
        {
            src.File($"Show/e{i:00}.bin", 6 * 1024 * 1024, seed: i);
        }

        var show = Path.Combine(src.Path, "Show");
        await using var disk = await VirtualDisk.CreateAsync(isolated ? "XPISO" : "XPSHR");

        // Lento a propósito: el disco virtual escribe al instante y desconectarlo tarda casi 2 s en Windows.
        var writes = 0;
        var middle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tap = new IoTap
        {
            BeforeWrite = () =>
            {
                if (Interlocked.Increment(ref writes) == 20)
                {
                    middle.TrySetResult();
                }

                return Task.Delay(100);
            },
        };
        await using var engine = Engines.Create(new EngineSetup { SharedChunk = 1024 * 1024, Tap = tap });
        var setup = new TargetSetup { Isolated = isolated, IsolatedRead = isolated ? (1024 * 1024, 8L * 1024 * 1024) : null };
        var target = await engine.AddTargetAsync(disk.Root, setup);
        var job = engine.Copy([show], [target]);
        await middle.Task.WaitAsync(_timeout, Ct);
        await disk.DetachAsync();

        await UntilAsync(async () => !await engine.IsConnectedAsync(target), "desconectado");
        Assert.False(job.Completion.IsCompleted);

        // Quien usa el motor registra el disco que aparece, como siempre: la marca lo reconoce.
        var root = await disk.AttachAsync();
        Assert.Equal(target.Handle, (await engine.AddTargetAsync(root, setup)).Handle);
        Assert.Equal(new Outcome(12, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));

        // macOS deja sus «._» en exFAT, como al copiar con el Finder: no son de la copia.
        foreach (var dot in Directory.EnumerateFiles(root, "._*", SearchOption.AllDirectories))
        {
            File.Delete(dot);
        }

        Assertions.SameTree(show, Path.Combine(root, "Show"));
        Assertions.NoPartials(root);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "Show")))
        {
            using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            { }
            File.Delete(file);
        }
    }

    /// <summary>Una memoria FAT32 que se quita a mitad varias veces, y cada vez vuelve con algo cambiado: siempre es la misma, y la copia termina.</summary>
    [Fact]
    public async Task Pulled_again_and_again_with_its_files_changed_it_is_always_the_same()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("XPRESS_REAL_DISCONNECT") == "1" && !OperatingSystem.IsLinux(), "Solo con XPRESS_REAL_DISCONNECT=1 en macOS o Windows.");
        using var src = new TempDir("src");
        for (var i = 0; i < 12; i++)
        {
            src.File($"Show/e{i:00}.bin", 6 * 1024 * 1024, seed: i);
        }

        await using var disk = await VirtualDisk.CreateAsync("XPUUID", isFat: true);
        var writes = 0;
        var pulls = new[] { 12, 30, 48 }.ToDictionary(at => at, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        var tap = new IoTap
        {
            BeforeWrite = () =>
            {
                if (pulls.TryGetValue(Interlocked.Increment(ref writes), out var pull))
                {
                    pull.TrySetResult();
                }

                return Task.Delay(100);
            },
        };
        await using var engine = Engines.Create(new EngineSetup { SharedChunk = 1024 * 1024, Tap = tap });
        var setup = new TargetSetup { Isolated = true, IsolatedRead = (1024 * 1024, 8L * 1024 * 1024) };
        var target = await engine.AddTargetAsync(disk.Root, setup);
        var job = engine.Copy([Path.Combine(src.Path, "Show")], [target]);
        var uuid = "";

        // En otro equipo empezaron otra copia; le borraron la marca; le borraron el uuid.
        Action<string>[] changes =
        [
            root =>
            {
                uuid = File.ReadAllText(Path.Combine(root, Paths.DeviceUuid));
                File.Delete(Path.Combine(root, Paths.SessionMarker));
                File.WriteAllText(Path.Combine(root, Paths.SessionMarker), $"XPRESS-COPY-SESSION\n{Guid.NewGuid():D}\n");
            },
            root => File.Delete(Path.Combine(root, Paths.SessionMarker)),
            root => File.Delete(Path.Combine(root, Paths.DeviceUuid)),
        ];
        foreach (var (pull, change) in pulls.Values.Zip(changes))
        {
            await pull.Task.WaitAsync(_timeout, Ct);
            await disk.DetachAsync();
            await UntilAsync(async () => !await engine.IsConnectedAsync(target), "desconectado");
            var root = await disk.AttachAsync();
            change(root);
            Assert.Equal(target.Handle, (await engine.AddTargetAsync(root, setup)).Handle);
        }

        Assert.Equal(new Outcome(12, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        await UntilAsync(() => Task.FromResult(File.Exists(Path.Combine(disk.Root, Paths.DeviceUuid))), "vuelve a llevar su uuid");
        Assert.Equal(uuid, await File.ReadAllTextAsync(Path.Combine(disk.Root, Paths.DeviceUuid), Ct));
        Assertions.NoPartials(disk.Root);
    }

    private static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + _timeout;
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No se cumplió: {what}");
            await Task.Delay(50, Ct);
        }
    }

    /// <summary>Un disco que se conecta y se desconecta de verdad.</summary>
    private sealed class VirtualDisk(TempDir home, string label) : IAsyncDisposable
    {
        private readonly string _image = Path.Combine(home.Path, OperatingSystem.IsWindows() ? "disk.vhdx" : "disk.dmg");

        public string Root { get; private set; } = "";

        public static async Task<VirtualDisk> CreateAsync(string label, bool isFat = false)
        {
            var disk = new VirtualDisk(new TempDir("disk"), label);
            if (OperatingSystem.IsMacOS())
            {
                await RunAsync("hdiutil", "create", "-size", "200m", "-fs", isFat ? "MS-DOS FAT32" : "ExFAT", "-volname", label, "-o", disk._image);
            }
            else
            {
                await DiskPartAsync($"create vdisk file=\"{disk._image}\" maximum=200 type=expandable", $"select vdisk file=\"{disk._image}\"",
                    "attach vdisk", "create partition primary", $"format fs={(isFat ? "fat32" : "exfat")} quick label={label}", "assign", "detach vdisk");
            }

            await disk.AttachAsync();
            return disk;
        }

        public async Task<string> AttachAsync()
        {
            if (OperatingSystem.IsMacOS())
            {
                await RunAsync("hdiutil", "attach", _image, "-nobrowse");
            }
            else
            {
                await DiskPartAsync($"select vdisk file=\"{_image}\"", "attach vdisk");
            }

            await UntilAsync(() => Task.FromResult(DriveInfo.GetDrives().Any(IsThis)), $"aparece {label}");
            return Root = DriveInfo.GetDrives().First(IsThis).RootDirectory.FullName;
        }

        private bool IsThis(DriveInfo drive) => OperatingSystem.IsMacOS() ? drive.Name == $"/Volumes/{label}" : drive.IsReady && drive.VolumeLabel == label;

        /// <summary>A la fuerza, con ficheros abiertos.</summary>
        public Task DetachAsync() => OperatingSystem.IsMacOS()
            ? RunAsync("hdiutil", "detach", Root, "-force")
            : DiskPartAsync($"select vdisk file=\"{_image}\"", "detach vdisk");

        public async ValueTask DisposeAsync()
        {
            if (Directory.Exists(Root))
            {
                await DetachAsync();
            }

            home.Dispose();
        }

        private static async Task DiskPartAsync(params string[] commands)
        {
            using var script = new TempDir("diskpart");
            var file = Path.Combine(script.Path, "script.txt");
            await File.WriteAllLinesAsync(file, commands);
            await RunAsync("diskpart", "/s", file);
        }

        private static async Task RunAsync(string program, params string[] args)
        {
            using var process = Process.Start(new ProcessStartInfo(program, args) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            var (output, error) = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
            await process.WaitForExitAsync();
            Assert.True(process.ExitCode == 0, $"{program} {string.Join(' ', args)}: {await output}{await error}");
        }
    }
}
