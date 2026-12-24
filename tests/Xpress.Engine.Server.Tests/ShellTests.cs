using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Server.Tests;

/// <summary>Lo que pide una shell por el pipe, y quién puede hablar con el servidor desde un navegador.</summary>
public sealed class ShellTests : IDisposable
{
    private readonly TempDir _src = new("src");
    private readonly TempDir _usb = new("usb");
    private readonly string _pipe = $"xpress-{Guid.NewGuid():N}"[..20];

    [Fact]
    public async Task A_copy_asked_through_the_pipe_is_done()
    {
        var file = _src.File("a.bin", 5);
        await using var server = await TestServer.StartAsync(devices: new FakeDevices().Plug(_usb.Path).Source, pipe: _pipe);
        while ((await server.GetAsync("copy/devices")).Body!.AsArray() is not [{ } device] || device["target"] is null)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        await server.FinishedAsync((long)(await AskAsync(new { sources = new[] { file } }))["jobId"]!);
        Assert.Equal(["a.bin"], Names());
        await server.FinishedAsync((long)(await AskAsync(new { sources = new[] { _src.File("b.bin", 5) }, target = Path.Combine(_usb.Path, "x") }))["jobId"]!);
        Assert.Equal(["a.bin", "b.bin"], Names());
        Assert.Equal(2, (await server.GetAsync("copy/recent")).Body!.AsArray().Count);

        Assert.True((bool)(await AskAsync(new { sources = new[] { file }, favorite = true }))["ok"]!);
        Assert.Single((await server.GetAsync("copy/favorites")).Body!.AsArray());
        Assert.Equal("No hay orígenes.", (string)(await AskAsync(new { }))["error"]!);
        Assert.StartsWith("No se encuentra el origen", (string)(await AskAsync(new { sources = new[] { file + "x" } }))["error"]!);
        Assert.StartsWith("No hay dispositivo", (string)(await AskAsync(new { sources = new[] { file }, target = _src.Path }))["error"]!);
        Assert.Equal("JSON no válido.", (string)(await SendAsync("{ roto"))["error"]!);
    }

    // Una detrás de otra, sin respiro: ninguna cae en el hueco entre atender a una y volver a escuchar.
    [Fact]
    public async Task No_request_in_a_row_is_lost()
    {
        await using var server = await TestServer.StartAsync(pipe: _pipe);
        for (var i = 0; i < 300; i++)
        {
            Assert.Equal("JSON no válido.", (string)(await SendAsync("{ roto"))["error"]!);
        }
    }

    [Theory]
    [InlineData("tauri://localhost", true)]
    [InlineData("http://localhost:5173", true)]
    [InlineData("http://localhost.malo.com", false)]
    [InlineData("https://malo.com", false)]
    public async Task Only_the_app_can_read_from_a_browser(string origin, bool allowed)
    {
        await using var server = await TestServer.StartAsync();
        Assert.Equal(allowed, await server.AllowsAsync(origin));
    }

    [Fact]
    public async Task What_is_not_there_cannot_be_opened()
    {
        await using var server = await TestServer.StartAsync();
        foreach (var path in new[] { Path.Combine(_src.Path, "x"), "x", "https://x.com" })
        {
            Assert.Equal(404, (await server.PostAsync("copy/explorer/open", new { path })).Status);
        }
    }

    /// <summary>Qué ficheros hay en el dispositivo, estén en la carpeta que estén.</summary>
    private IEnumerable<string> Names() => Assertions.Files(_usb.Path).Select(f => Path.GetFileName(f)!).Order();

    private Task<JsonNode> AskAsync(object request) => SendAsync(System.Text.Json.JsonSerializer.Serialize(request));

    private async Task<JsonNode> SendAsync(string line)
    {
        await using var pipe = new NamedPipeClientStream(".", _pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await pipe.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), TestContext.Current.CancellationToken);
        using var reader = new StreamReader(pipe);
        return JsonNode.Parse((await reader.ReadLineAsync(TestContext.Current.CancellationToken))!)!;
    }

    public void Dispose()
    {
        _src.Dispose();
        _usb.Dispose();
    }
}
