using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Tests;

/// <summary>Con qué arranca el programa y cuándo se cierra.</summary>
public sealed class StartTests
{
    [Fact]
    public void It_reads_what_it_is_started_with()
    {
        var plain = ServerOptions.Parse([]);
        Assert.Equal((5199, null, null), (plain.Port, plain.Pipe, plain.ParentId));
        var app = ServerOptions.Parse(["--port", "6000", "--parent", "42", "--pipe", "--data", "/datos"]);
        Assert.Equal((6000, 42, "/datos"), (app.Port, app.ParentId, app.DataFolder));
        Assert.NotNull(app.Pipe);   // sin nombre, el de siempre
        Assert.Equal("otro", ServerOptions.Parse(["--pipe", "otro"]).Pipe);
    }

    [Fact]
    public async Task It_closes_when_who_started_it_dies()
    {
        using var parent = Process.Start(OperatingSystem.IsWindows() ? new ProcessStartInfo("ping", "-n 60 127.0.0.1") : new ProcessStartInfo("sleep", "60"))!;
        await using var app = WebApplication.CreateSlimBuilder().Build();
        app.StopWithParent(parent.Id);
        Assert.False(app.Lifetime.ApplicationStopping.IsCancellationRequested);
        parent.Kill();
        for (var limit = DateTime.UtcNow.AddSeconds(5); !app.Lifetime.ApplicationStopping.IsCancellationRequested && DateTime.UtcNow < limit;)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.True(app.Lifetime.ApplicationStopping.IsCancellationRequested);
    }

    [Fact]
    public async Task It_closes_when_asked()
    {
        IHostApplicationLifetime? life = null;
        await using var server = await TestServer.StartAsync(app => life = app.Lifetime);
        Assert.Equal(200, (await server.PostAsync("server/close")).Status);
        Assert.True(life!.ApplicationStopping.IsCancellationRequested);
    }
}
