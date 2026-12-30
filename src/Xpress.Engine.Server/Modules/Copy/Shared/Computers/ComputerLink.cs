using System.Net;
using System.Text.Json;
using Xpress.Engine.Copy;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Computers;

/// <summary>
/// Hablar con otro equipo. Si no se llega a él, <see cref="ReasonCode.TargetDisconnected"/>, y se le espera; si contesta que no deja,
/// <see cref="UnauthorizedAccessException"/>, y no hay nada que esperar.
/// </summary>
internal sealed class ComputerLink(ServerTexts texts, JsonSerializerOptions json) : IDisposable
{
    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(3) })
    {
        Timeout = TimeSpan.FromMinutes(5),   // recorrer una carpeta enorme tarda en contestar
    };

    private volatile Place? _place;

    private sealed record Place(string Url, string? Key);

    public void Open(Uri url, string? key) => _place = new Place(url.AbsoluteUri.TrimEnd('/'), key);

    /// <summary>Desde ya no se le pide nada.</summary>
    public void Close() => _place = null;

    public GivenEntry? Look(string name, CancellationToken cancel = default) => Ask<EntryFound>("entry", name, cancel).Entry;

    public IReadOnlyList<GivenEntry>? List(string name) => Ask<FolderListed>("folder", name).Entries;

    public FolderWalked Walk(string name) => Ask<FolderWalked>("files", name);

    /// <summary>Lo que lleva dentro un fichero, desde un byte. Hay que cerrarla.</summary>
    public HttpResponseMessage Read(string name, long from) => Send($"content?name={Uri.EscapeDataString(name)}&from={from}");

    private T Ask<T>(string route, string name, CancellationToken cancel = default) where T : class
    {
        using var answer = Send($"{route}?name={Uri.EscapeDataString(name)}", cancel);
        return Reached(() =>
        {
            using var body = answer.Content.ReadAsStream(cancel);
            return JsonSerializer.Deserialize<Result<T>>(body, json)?.Data;
        }) ?? throw Unreachable();
    }

    private HttpResponseMessage Send(string route, CancellationToken cancel = default)
    {
        var place = _place ?? throw new UnauthorizedAccessException(texts.Text("ComputerGone"));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{place.Url}/copy/given/{route}");
        if (place.Key is { } key)
        {
            request.Headers.Add(AccessKey.Header, key);
        }

        var answer = Reached(() => _http.Send(request, HttpCompletionOption.ResponseHeadersRead, cancel));
        if (answer.IsSuccessStatusCode)
        {
            return answer;
        }

        using (answer)
        {
            throw Refused(answer);
        }
    }

    /// <summary>502 y 504 los da quien está en medio cuando no llega a él; lo demás lo dice él.</summary>
    private Exception Refused(HttpResponseMessage answer) => answer.StatusCode switch
    {
        HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout => Unreachable(),
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new UnauthorizedAccessException(Why(answer)),
        HttpStatusCode.NotFound => new FileNotFoundException(Why(answer)),
        _ => new IOException(Why(answer)),
    };

    private string Why(HttpResponseMessage answer)
    {
        try
        {
            using var body = answer.Content.ReadAsStream();
            return JsonSerializer.Deserialize<Result>(body, json)?.Error?.Message ?? texts.Text("ComputerRefused");
        }
        catch (Exception e) when (e is JsonException or IOException or HttpRequestException) { return texts.Text("ComputerRefused"); }
    }

    /// <summary>Lo que falla por el camino es que no se llega a él. Solo para lo que habla con la red.</summary>
    public static T Reached<T>(Func<T> talk)
    {
        try
        {
            return talk();
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException or JsonException) { throw Unreachable(); }
    }

    private static ReasonException Unreachable() => new(ReasonCode.TargetDisconnected);

    public void Dispose() => _http.Dispose();
}
