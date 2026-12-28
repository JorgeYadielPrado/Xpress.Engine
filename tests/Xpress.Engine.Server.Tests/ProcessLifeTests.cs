using System.Diagnostics;
using Xpress.Engine.Copy.Tests;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Tests;

/// <summary>El servidor acaba con la app que lo arrancó, muera cuando muera.</summary>
public sealed class ProcessLifeTests
{
    private static Process Parent() =>
        Process.Start(OperatingSystem.IsWindows() ? new ProcessStartInfo("ping", "-n 60 127.0.0.1") { RedirectStandardOutput = true } : new ProcessStartInfo("sleep", "60"))!;

    [Fact]
    public async Task It_stops_when_the_one_that_started_it_dies()
    {
        using var data = new TempDir("data");
        using var parent = Parent();
        await using var app = ServerApp.Build(new ServerOptions(Port: 0, data.Path, new FakeDevices().Source, null, ToolsFolder: data.Path));
        var stopping = app.Lifetime.ApplicationStopping;
        app.StopWithParent(parent.Id);
        await app.StartAsync(TestContext.Current.CancellationToken);
        Assert.False(stopping.IsCancellationRequested);

        parent.Kill();
        Assert.True(await Task.Run(() => stopping.WaitHandle.WaitOne(TimeSpan.FromSeconds(10))));
    }

    // Se lanzaba en un hilo suelto, y eso tumba el proceso entero: aquí, el de las pruebas.
    [Fact]
    public async Task If_it_dies_with_the_server_already_closed_nothing_falls()
    {
        using var data = new TempDir("data");
        using var parent = Parent();
        var app = ServerApp.Build(new ServerOptions(Port: 0, data.Path, new FakeDevices().Source, null, ToolsFolder: data.Path));
        var stopping = app.Lifetime.ApplicationStopping;
        app.StopWithParent(parent.Id);
        await app.DisposeAsync();

        parent.Kill();
        Assert.True(await Task.Run(() => stopping.WaitHandle.WaitOne(TimeSpan.FromSeconds(10))));
    }
}
