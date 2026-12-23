using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Xpress.Engine.Host.Services.Network;

/// <summary>
/// Un disco de otro equipo como destino: cada operación del engine es una llamada TLS a la app de
/// ese equipo, que escribe con su driver de carpetas. Si el equipo no responde, el disco «no está»
/// (<see cref="RootExists"/> false) y el destino pasa a desconectado sin gastar reintentos.
/// <para>También es su explorador (<see cref="ITargetBrowser"/>): mirar, carpeta nueva, renombrar y borrar.</para>
/// <para>La raíz es una ruta de este equipo que nunca existe: solo es la clave del destino.</para>
/// </summary>
internal sealed class RemoteTargetDriver : ITargetDriver, ITargetBrowser
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;
    private readonly Peer _peer;
    private readonly string _device;
    private readonly HttpClient _quick;
    private readonly HttpClient _data;
    private readonly Func<RemoteDevice?> _listed;

    /// <param name="listed">
    /// El disco tal como lo cuenta ahora la lista de la red (que pregunta al equipo en segundo plano),
    /// o null si ya no sale: el equipo no responde, o el disco se quitó o se ocultó allí.
    /// </param>
    public RemoteTargetDriver(Peer peer, string device, string root, Func<RemoteDevice?> listed)
    {
        _peer = peer;
        _device = device;
        Root = root;
        _listed = listed;
        _quick = PeerHttp.Create(peer.CertificateHash, TimeSpan.FromSeconds(4), token: peer.Token);
        // Un trozo de varios MB por wifi, o un disco lento al otro lado: más margen.
        _data = PeerHttp.Create(peer.CertificateHash, TimeSpan.FromMinutes(2), token: peer.Token);
    }

    public string Root { get; }

    public TargetDriverCapabilities Capabilities { get; } = new()
    {
        WritesInChunks = true,
        WritesAtOffset = false,
        Renames = true,
        SetsDate = true,
        Unbuffered = false,
        FileSystem = false,
    };

    // Las sondas del engine van con plazo (2 s) y una conexión nueva por wifi, con su saludo TLS,
    // puede tardar más: «tarda» no es «no está» y el destino nunca pasaría a desconectado (ni se
    // engancharía al volver). Por eso no preguntan al equipo: miran la lista de la red, que sí lo
    // hace en segundo plano. Un equipo que se va tarda como mucho un repaso de la lista en notarse.
    public bool RootExists() => _listed() is not null;

    public bool Responds() => _listed() is not null;

    public long? FreeSpace() => _listed()?.FreeBytes;

    public IReadOnlyList<TargetFileStat?> Stat(IReadOnlyList<string> paths) =>
        Send<List<TargetFileStat?>>(_data, HttpMethod.Post, "stat", paths) ?? throw new IOException(HostTexts.Format("RemoteBadAnswer", _peer.Name));

    public ITargetPart OpenPart(TargetPartRequest request, Action<string>? abandoned = null)
    {
        AgentPartOpened? answer;
        try
        {
            answer = Send<AgentPartOpened>(_data, HttpMethod.Post, "parts", new AgentPartRequest(request.Path, request.Length, request.LastWriteUtc, request.Verify));
        }
        catch (UnreachableException) { throw Gone(); }
        var opened = answer
            ?? throw new IOException(HostTexts.Format("RemoteBadAnswer", _peer.Name));
        foreach (var path in opened.Abandoned) abandoned?.Invoke(path);
        return new Part(this, opened.Id, opened.Path);
    }

    /// <summary>
    /// Se cortó la red a mitad de un fichero: no es un fallo suyo. La lista de equipos tarda en enterarse (aguanta un par de repasos);
    /// así el destino pasa ya a desconectado y sus ficheros esperan sin gastar reintentos.
    /// </summary>
    private static IOException Gone() => EngineErrors.Reason(ReasonCode.TargetDisconnected);

    public bool DeletePart(string path)
    {
        try { return Send<bool>(_quick, HttpMethod.Post, "delete-part", path); }
        catch (Exception e) when (e is IOException or HttpRequestException or TaskCanceledException or JsonException)
        {
            return false;   // se queda: nunca parece completo
        }
    }

    public Guid? ReadMarker() => TryReadMarker(out var marker) ? marker : null;

    /// <summary>Si el equipo no contesta no se sabe si la tiene: nunca se toma por un disco nuevo ni por otro.</summary>
    public bool TryReadMarker(out Guid? marker)
    {
        marker = null;
        if (_listed() is null) return false;
        try
        {
            marker = Send<Guid?>(_quick, HttpMethod.Get, "marker");
            return true;
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            return false;
        }
    }

    public void WriteMarker(Guid sessionId) => Send<bool>(_quick, HttpMethod.Put, "marker", sessionId);

    public void DeleteMarker() => Send<bool>(_quick, HttpMethod.Delete, "marker");

    // ───── Explorador ─────

    public IReadOnlyList<TargetEntry>? List(string folder, bool recursive = false, bool hidden = false) =>
        (Send<AgentListing>(recursive ? _data : _quick, HttpMethod.Get, "list",
            extra: $"&path={Uri.EscapeDataString(folder)}&recursive={(recursive ? "true" : "false")}&hidden={(hidden ? "true" : "false")}")
            ?? throw new IOException(HostTexts.Format("RemoteBadAnswer", _peer.Name))).Entries;

    public TargetEntry? Entry(string path) =>
        (Send<AgentFound>(_quick, HttpMethod.Get, "entry", extra: $"&path={Uri.EscapeDataString(path)}")
            ?? throw new IOException(HostTexts.Format("RemoteBadAnswer", _peer.Name))).Entry;

    public (long Free, long Total)? Space() => _listed() is { } d ? (d.FreeBytes, d.TotalBytes) : null;

    public void CreateFolder(string path) => Send<bool>(_quick, HttpMethod.Post, "folder", path);

    public void Move(string from, string to) => Send<bool>(_quick, HttpMethod.Post, "move", new AgentMove(from, to));

    // Una carpeta grande puede tardar en irse: más margen.
    public void Delete(string path) => Send<bool>(_data, HttpMethod.Post, "delete", path);

    private Uri Url(string action, string? extra = null) =>
        PeerHttp.Url(_peer.Address, _peer.Port, $"/agent/fs/{action}") is var u
            ? new UriBuilder(u) { Query = $"device={Uri.EscapeDataString(_device)}{extra}" }.Uri
            : throw new InvalidOperationException();

    /// <summary>No se pudo hablar con el equipo.</summary>
    private sealed class UnreachableException(string message, Exception inner) : IOException(message, inner);

    /// <summary>Con otro certificado sí contesta alguien, pero no es él: eso se dice, no se espera a que vuelva.</summary>
    private IOException Failed(HttpRequestException e) => e.InnerException is System.Security.Authentication.AuthenticationException
        ? new IOException(PeerHttp.Describe(e, _peer.Name).Error, e) : new UnreachableException(PeerHttp.Describe(e, _peer.Name).Error, e);

    /// <summary>Llamada síncrona (las del driver lo son); los fallos salen como <see cref="IOException"/>.</summary>
    private T? Send<T>(HttpClient http, HttpMethod method, string action, object? body = null, string? extra = null)
    {
        using var request = new HttpRequestMessage(method, Url(action, extra));
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        HttpResponseMessage response;
        try { response = http.Send(request); }
        catch (HttpRequestException e) { throw Failed(e); }
        catch (TaskCanceledException e) { throw new UnreachableException(HostTexts.Format("RemoteNotResponding", _peer.Name), e); }
        using (response)
        {
            using var stream = response.Content.ReadAsStream();
            if (!response.IsSuccessStatusCode) throw Failure(response.StatusCode, stream);
            return stream.CanSeek && stream.Length == 0 ? default : JsonSerializer.Deserialize<T>(stream, Json);
        }
    }

    private async Task<T?> SendAsync<T>(HttpMethod method, string action, string? extra, HttpContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, Url(action, extra)) { Content = content };
        HttpResponseMessage response;
        try { response = await _data.SendAsync(request, ct).ConfigureAwait(false); }
        catch (HttpRequestException e) { throw Failed(e); }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested) { throw new UnreachableException(HostTexts.Format("RemoteNotResponding", _peer.Name), e); }
        using (response)
        {
            var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                if (!response.IsSuccessStatusCode) throw Failure(response.StatusCode, stream);
                return stream.CanSeek && stream.Length == 0 ? default : await JsonSerializer.DeserializeAsync<T>(stream, Json, ct).ConfigureAwait(false);
            }
        }
    }

    private IOException Failure(HttpStatusCode status, Stream body)
    {
        string? error = null;
        try { error = JsonSerializer.Deserialize<AgentError>(body, Json)?.Error; }
        catch (JsonException) { error = null; }   // sin cuerpo legible: vale el código
        return status == HttpStatusCode.Unauthorized
            ? new IOException(HostTexts.Format("RemoteNoLongerPaired", _peer.Name))
            : new IOException(error ?? HostTexts.Format("RemoteAnswered", _peer.Name, (int)status));
    }

    private sealed record AgentError(string? Error);

    private sealed class Part(RemoteTargetDriver driver, Guid id, string path) : ITargetPart
    {
        public string Path { get; } = path;

        public ValueTask WriteAsync(ReadOnlyMemory<byte> data, long offset, CancellationToken cancellationToken) =>
            AskAsync(HttpMethod.Put, "write", $"&part={id}&offset={offset}", new ReadOnlyMemoryContent(data), cancellationToken);

        public ValueTask CompleteAsync(CancellationToken cancellationToken) => AskAsync(HttpMethod.Post, "complete", $"&part={id}", null, cancellationToken);

        private async ValueTask AskAsync(HttpMethod method, string action, string extra, HttpContent? content, CancellationToken ct)
        {
            try { await driver.SendAsync<bool>(method, action, extra, content, ct).ConfigureAwait(false); }
            catch (UnreachableException) { throw Gone(); }
        }

        public async ValueTask<bool> AbortAsync()
        {
            try { return await driver.SendAsync<bool>(HttpMethod.Post, "abort", $"&part={id}", null, CancellationToken.None).ConfigureAwait(false); }
            catch (IOException) { return false; }   // el engine lo borra cuando el equipo vuelva
        }
    }
}
