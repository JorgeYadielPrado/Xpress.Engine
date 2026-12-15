using Microsoft.Extensions.DependencyInjection;
using Xpress.Engine.Host.Hosting;

namespace Xpress.Engine.Host.Tests;

/// <summary>El pipe de la shell no se lanza y se olvida: el host lo espera al parar.</summary>
[Collection("host")]
public sealed class ShellPipeTests
{
    [Fact]
    public async Task The_host_waits_for_the_shell_pipe_when_it_stops()
    {
        var host = new HostFixture();
        await host.InitializeAsync();
        HostTasks tasks;
        try
        {
            host.App.StartShellPipe("xp-" + Guid.NewGuid().ToString("N")[..8]);
            tasks = host.Services.GetRequiredService<HostTasks>();
            Assert.Equal(1, tasks.Running);
        }
        finally
        {
            await host.DisposeAsync();
        }
        Assert.Equal(0, tasks.Running);
    }
}
