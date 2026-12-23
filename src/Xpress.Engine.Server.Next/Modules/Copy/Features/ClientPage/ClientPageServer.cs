using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.ClientPage;

/// <param name="ShowFiles">Enseñar también el nombre del fichero que se copia.</param>
internal sealed record ClientPageSettings(bool Enabled = false, bool ShowFiles = true);

/// <summary>
/// La página para los clientes: un servidor aparte, con su puerto, que solo sabe enseñar cómo va la copia. La API no existe en él. Apagada, el
/// puerto no escucha.
/// </summary>
internal sealed class ClientPageServer(CopyModuleOptions options, CopyFolders folders, IOptions<JsonOptions> format, ProgressTaker progress, CopyErrors errors, ILogger<ClientPageServer> log)
    : IHostedService, IAsyncDisposable
{
    private readonly JsonSerializerOptions _json = format.Value.SerializerOptions;
    private readonly JsonStore<ClientPageSettings> _settings = new(folders.ClientPage, format.Value.SerializerOptions, saved => saved ?? new ClientPageSettings());
    private readonly SemaphoreSlim _turn = new(1, 1);
    private WebApplication? _open;
    private bool _failed;

    /// <summary>Por qué no está abierta, si se pidió y no se pudo.</summary>
    public Error? Problem => _failed ? errors.ClientPageNotOpen(options.ClientPage.Port) : null;

    public ClientPageView View => new(_settings.Current.Enabled, _settings.Current.ShowFiles, _open is not null, Port, LocalNetwork.Addresses(), Problem?.Message);

    private int Port => _open is { } open ? new Uri(open.Urls.First()).Port : options.ClientPage.Port;

    public async Task ChangeAsync(Changes<ClientPageSettings> changes)
    {
        await _settings.ChangeAsync(now => changes.ApplyTo(now, _json));
        await ApplyAsync();
    }

    /// <summary>La enciende, si no lo estaba, y vuelve a intentarlo si no se pudo.</summary>
    public async Task TurnOnAsync()
    {
        await _settings.ChangeAsync(now => now with { Enabled = true });
        await ApplyAsync();
    }

    /// <summary>Si estaba encendida, se abre al arrancar. Con el puerto ocupado, la copia sigue y se dice.</summary>
    public Task StartAsync(CancellationToken cancel) => ApplyAsync();

    public Task StopAsync(CancellationToken cancel) => InTurnAsync(CloseAsync);

    public async ValueTask DisposeAsync() => await InTurnAsync(CloseAsync);

    private Task ApplyAsync() => InTurnAsync(() => !_settings.Current.Enabled ? CloseAsync() : _open is null ? OpenAsync() : Task.CompletedTask);

    private async Task InTurnAsync(Func<Task> action)
    {
        await _turn.WaitAsync();
        try { await action(); }
        finally { _turn.Release(); }
    }

    private async Task OpenAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(k => k.Listen(options.ClientPage));
        builder.Logging.ClearProviders();
        var app = builder.Build();
        app.Run(context => ClientPageContent.AnswerAsync(context, async () => JsonSerializer.SerializeToUtf8Bytes(await progress.TakeAsync(_settings.Current.ShowFiles), _json)));
        try
        {
            await app.StartAsync();
            (_open, _failed) = (app, false);
        }
        catch (IOException e)
        {
            await app.DisposeAsync();
            _failed = true;
            log.LogWarning(e, "{Port}", options.ClientPage.Port);
        }
    }

    private async Task CloseAsync()
    {
        _failed = false;
        if (_open is not { } open) return;
        _open = null;
        await open.DisposeAsync();
    }
}
