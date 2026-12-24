using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Modules.Copy.Shared.Drops;
using Xpress.Engine.Server.Modules.Copy.Shared.Favorites;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Shell;

/// <summary>Lo que pide una shell: una copia, como al tirar en la ventana, o guardar un favorito. Pase lo que pase, contesta.</summary>
internal sealed class ShellRequests(
    CopyEngine engine, SeenDevices devices, DeviceTargets places, DropStarter starter, NewFavorites news, FavoriteStore favorites, ServerTexts texts, ILogger<ShellRequests> log)
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private sealed record Request(IReadOnlyList<string>? Sources = null, string? Target = null, bool Favorite = false);

    private sealed record Answer(bool Ok, long? JobId = null, string? Error = null);

    public async Task<string> AnswerAsync(string? line)
    {
        CultureInfo.CurrentUICulture = texts.Language;
        Answer answer;
        try
        {
            answer = await DoAsync(line);
        }
        catch (JsonException) { answer = Fails("PipeInvalidJson"); }
        catch (Exception e)
        {
            log.LogWarning(e, "Pipe");
            answer = new Answer(false, Error: engine.Describe(e));
        }
        return JsonSerializer.Serialize(answer, _json);
    }

    private async Task<Answer> DoAsync(string? line)
    {
        if (line is null)
        {
            return Fails("PipeEmpty");
        }

        var request = JsonSerializer.Deserialize<Request>(line, _json);
        List<string> sources = [.. (request?.Sources ?? []).Select(s => s.Trim()).Where(s => s.Length > 0)];
        if (sources.Count == 0)
        {
            return Fails("PipeNoSources");
        }

        if (sources.Find(s => !Path.Exists(s)) is { } missing)
        {
            return Fails("PipeSourceNotFound", missing);
        }

        if (request!.Favorite)
        {
            var favorite = news.OfPaths(sources, null);
            if (!favorite.Ok)
            {
                return new Answer(false, Error: favorite.Error.Message);
            }

            await favorites.AddAsync(favorite.Data);
            return new Answer(true);
        }
        IReadOnlyList<int> targets;
        if (string.IsNullOrWhiteSpace(request.Target))
        {
            targets = [.. (await engine.SnapshotAsync()).Targets.Where(t => t.IsConnected).Select(t => t.Id.Value)];
        }
        else if (devices.At(Path.GetFullPath(request.Target.Trim())) is { } device)
        {
            targets = [(await places.OfAsync(device)).Value];
        }
        else
        {
            return Fails("PipeNoDevice", request.Target);
        }

        if (targets.Count == 0)
        {
            return Fails("PipeNoTargets");
        }

        var started = await starter.StartAsync(new CopyRequest(sources, targets));
        return started.Ok ? new Answer(true, started.Data.Id) : new Answer(false, Error: started.Error.Message);
    }

    private Answer Fails(string text, params object[] args) => new(false, Error: texts.Text(text, args));
}
