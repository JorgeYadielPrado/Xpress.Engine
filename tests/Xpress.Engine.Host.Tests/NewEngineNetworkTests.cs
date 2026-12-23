using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using Microsoft.Extensions.DependencyInjection;
using Xpress.Engine.Copy.Next;
using Xpress.Engine.Copy.Next.Tests;
using Xpress.Engine.Copy.Next.Tests.Phones;
using Xpress.Engine.Host.Services.Network;
using static Xpress.Engine.Copy.Next.Tests.Phones.PhoneKit;
using Old = Xpress.Engine.Copy;

namespace Xpress.Engine.Host.Tests;

/// <summary>
/// Copiar a un disco de otro equipo: dos apps de verdad que se hablan por TLS, y un cable entre ellas que se corta a mitad. Con el motor
/// nuevo y, lo del corte, también con el de ahora.
/// </summary>
[Collection("host")]
public sealed class NewEngineNetworkTests
{
    private static async Task<Old.ITargetDriver> DriverAsync(NetworkTests.Node from, NetworkTests.Node to, Cable cable)
    {
        await from.Pair(to, cable.Port);
        await from.WaitForDevice("DATOS · PC-A");
        var peer = Assert.Single((await from.Status()).Peers);
        return from.Services.GetRequiredService<RemoteDeviceProvider>().DriverFor(RemoteDeviceProvider.RootOf(peer.Id, "DATOS"))!;
    }

    private static async Task CutHalfwayAsync(Cable cable, long bytes)
    {
        var from = cable.Passed;
        await UntilAsync(() => cable.Passed - from > bytes, "va por la mitad");
        cable.Cut();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Files_reach_the_disk_of_another_computer_and_one_here(bool isolated)
    {
        using var src = new TempDir("src");
        using var here = new TempDir("here");
        await using var a = await NetworkTests.Node.Start("PC-A", "DATOS");
        await using var b = await NetworkTests.Node.Start("MAC-B", "FOTOS");
        await using var cable = new Cable(a.AgentPort);
        var driver = new OldDriver(await DriverAsync(b, a, cable), phone: false);
        var show = Show(src, 8, 700_000);
        src.File("Show/pequeño ñ.txt", 10);

        await using var engine = NewEngine();
        var there = await engine.AddTargetAsync(driver, Small with { Read = isolated ? ReadMode.Isolated : null });
        var disk = await engine.AddTargetAsync(here.Path);
        var result = await engine.Copy([show], [there, disk]).Ends();
        Assert.Equal((18, 0), (result.Completed, result.Failed));
        Assertions.SameTree(src.Path, a.DeviceRoot);
        Assertions.SameTree(src.Path, here.Path);

        // Otra vez: ya está todo (al otro lado se guarda la fecha). Y el espejo borra allí lo que sobra.
        File.WriteAllText(Path.Combine(a.DeviceRoot, "Show", "sobra.txt"), "x");
        result = await engine.Copy([show], [there], new CopyOptions { Mode = CopyMode.Mirror }).Ends();
        Assert.Equal((0, 0), (result.Completed, result.Failed));
        Assertions.SameTree(src.Path, a.DeviceRoot);
    }

    [Fact]
    public async Task It_keeps_the_contract_of_a_driver()
    {
        await using var a = await NetworkTests.Node.Start("PC-A", "DATOS");
        await using var b = await NetworkTests.Node.Start("MAC-B", "FOTOS");
        await using var cable = new Cable(a.AgentPort);
        var driver = await DriverAsync(b, a, cable);
        Assert.Empty(await DriverContract.BrokenAsync(() =>
        {
            Directory.Delete(a.DeviceRoot, recursive: true);
            Directory.CreateDirectory(a.DeviceRoot);
            return new OldDriver(driver, phone: false);
        }));
    }

    // Como en la app: la lista de equipos aguanta tres repasos sin respuesta, y mientras el disco «sigue ahí».
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(2);

    // Se corta la red a mitad de un fichero: espera sin gastar reintentos, y al volver sigue solo.
    [Fact]
    public async Task A_cut_in_the_network_waits_and_goes_on()
    {
        using var src = new TempDir("src");
        await using var a = await NetworkTests.Node.Start("PC-A", "DATOS");
        await using var b = await NetworkTests.Node.Start("MAC-B", "FOTOS", refresh: Slow);
        await using var cable = new Cable(a.AgentPort);
        var driver = new OldDriver(await DriverAsync(b, a, cable), phone: false);
        var show = Show(src, 6, 20_000_000);

        await using var engine = NewEngine();
        var log = Log(engine);
        var there = await engine.AddTargetAsync(driver, Small);
        var job = engine.Copy([show], [there]);
        await CutHalfwayAsync(cable, 30_000_000);
        await UntilAsync(async () => !await there.IsConnectedAsync(), "desconectado");
        await Task.Delay(1500, Ct);   // la lista de equipos también se entera
        Assert.False(await there.IsConnectedAsync());
        Assert.False(job.Completion.IsCompleted);

        cable.Restore();
        Assert.Equal((6, 0), (await job.Ends()) is var r ? (r.Completed, r.Failed) : default);
        Assert.Empty(log.OfType<FileRetrying>());
        await UntilAsync(() => !Directory.EnumerateFiles(a.DeviceRoot, "*.xpart", SearchOption.AllDirectories).Any(), "sin parciales");
        Assertions.SameTree(src.Path, a.DeviceRoot);
    }

    [Fact]
    public async Task A_cut_in_the_network_waits_and_goes_on_with_the_engine_of_today()
    {
        using var src = new TempDir("src");
        await using var a = await NetworkTests.Node.Start("PC-A", "DATOS");
        await using var b = await NetworkTests.Node.Start("MAC-B", "FOTOS", refresh: Slow);
        await using var cable = new Cable(a.AgentPort);
        var driver = await DriverAsync(b, a, cable);
        var show = Show(src, 6, 20_000_000);

        await using var engine = Old.CopyEngine.Create(new Old.EngineOptions { SharedChunk = Chunk });
        var there = engine.AddTarget(driver);
        var retries = 0;
        _ = Task.Run(async () =>
        {
            await foreach (var e in engine.SubscribeEvents(Ct)) if (e is Old.FileRetrying) Interlocked.Increment(ref retries);
        }, Ct);
        var job = engine.Copy([show], [there]);
        await CutHalfwayAsync(cable, 30_000_000);
        await UntilAsync(() => !there.IsConnected, "desconectado");
        await Task.Delay(1500, Ct);
        Assert.False(there.IsConnected);
        cable.Restore();
        var result = await job.Completion.WaitAsync(Limit, Ct);
        Assert.Equal((6, 0, 0), (result.Completed, result.Failed, retries));
        await UntilAsync(() => !Directory.EnumerateFiles(a.DeviceRoot, "*.xpart", SearchOption.AllDirectories).Any(), "sin parciales");
        Assertions.SameTree(src.Path, a.DeviceRoot);
    }

    // La lista aún lo da por presente, pero el equipo no contesta: no se sabe si es uno que vuelve. No entra como otro, y se perdería su sesión.
    [Fact]
    public async Task One_that_does_not_answer_is_never_taken_for_a_new_disk()
    {
        await using var a = await NetworkTests.Node.Start("PC-A", "DATOS");
        await using var b = await NetworkTests.Node.Start("MAC-B", "FOTOS", refresh: Slow);
        await using var cable = new Cable(a.AgentPort);
        var driver = await DriverAsync(b, a, cable);
        cable.Cut();

        await using var next = NewEngine();
        Assert.Equal(ReasonCode.MarkerUnreadable, (await Assert.ThrowsAsync<ReasonException>(() => next.AddTargetAsync(new OldDriver(driver, phone: false)))).Code);
        await using var today = Old.CopyEngine.Create();
        Assert.Equal(Old.ReasonCode.MarkerUnreadable, Old.EngineErrors.ReasonOf(Assert.ThrowsAny<IOException>(() => today.AddTarget(driver))));

        cable.Restore();
        Assert.True(await (await next.AddTargetAsync(new OldDriver(driver, phone: false))).IsConnectedAsync());
    }
}
