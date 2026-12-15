using Xpress.Engine.Copy.Testing;

namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// El kit de contrato (<see cref="TargetDriverContract"/>) con los drivers que hay: el de disco y el
/// teléfono falso. Y que el kit de verdad detecta un driver que miente.
/// </summary>
public sealed class DriverContractTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_file_system_driver_keeps_the_contract()
    {
        var folders = new List<TempDir>();
        try
        {
            var failures = await TargetDriverContract.CheckAsync(() =>
            {
                var dir = new TempDir("contract");
                folders.Add(dir);
                return new FileSystemTargetDriver(dir.Path);
            }, Ct);
            Assert.Empty(failures);
        }
        finally
        {
            foreach (var dir in folders) dir.Dispose();
        }
    }

    [Fact]
    public async Task The_fake_phone_keeps_the_contract()
    {
        var failures = await TargetDriverContract.CheckAsync(() => new FakeMtpDriver(), Ct);
        Assert.Empty(failures);
    }

    [Fact]
    public async Task A_driver_that_shows_the_final_name_too_early_is_caught()
    {
        using var dir = new TempDir("contract");
        var failures = await TargetDriverContract.CheckAsync(() => new EagerDriver(new FileSystemTargetDriver(dir.Path)), Ct);
        Assert.Contains(failures, f => f.Rule == DriverRule.NoFinalNameUntilComplete);
    }

    // Dice que todo existe: incumple «sin nombre final hasta completar» (y Stat).
    private sealed class EagerDriver(FileSystemTargetDriver inner) : ITargetDriver
    {
        public string Root => inner.Root;
        public TargetDriverCapabilities Capabilities => inner.Capabilities;
        public bool RootExists() => inner.RootExists();
        public bool Responds() => inner.Responds();
        public long? FreeSpace() => inner.FreeSpace();
        public IReadOnlyList<TargetFileStat?> Stat(IReadOnlyList<string> paths) =>
            [.. paths.Select(_ => (TargetFileStat?)new TargetFileStat(1, DateTime.UtcNow))];
        public ITargetPart OpenPart(TargetPartRequest request, Action<string>? abandoned = null) => inner.OpenPart(request, abandoned);
        public bool DeletePart(string path) => inner.DeletePart(path);
        public Guid? ReadMarker() => inner.ReadMarker();
        public void WriteMarker(Guid sessionId) => inner.WriteMarker(sessionId);
        public void DeleteMarker() => inner.DeleteMarker();
    }
}
