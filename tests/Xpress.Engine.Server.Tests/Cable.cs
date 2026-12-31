using System.Net;
using System.Net.Sockets;

namespace Xpress.Engine.Server.Tests;

/// <summary>El cable de red entre dos servidores: se puede cortar al pasar unos bytes, y volver a poner.</summary>
internal sealed class Cable : IAsyncDisposable
{
    private readonly TcpListener _here = new(IPAddress.Loopback, 0);
    private readonly Uri _to;
    private readonly CancellationTokenSource _end = new();
    private readonly List<TcpClient> _open = [];
    private readonly Task _listening;
    private long _left = long.MaxValue;
    private volatile bool _isCut;

    public Cable(Uri to)
    {
        _to = to;
        _here.Start();
        Address = new UriBuilder(to) { Port = ((IPEndPoint)_here.LocalEndpoint).Port }.Uri;
        _listening = ListenAsync();
    }

    public Uri Address { get; }

    public bool IsCut => _isCut;

    /// <summary>Cuántas conexiones se han abierto.</summary>
    public int Connections { get; private set; }

    /// <summary>Se corta cuando hayan llegado esos bytes.</summary>
    /// <param name="stays">Sigue cortado hasta <see cref="Plug"/>; si no, solo se caen las conexiones de ahora.</param>
    public void CutAfter(long bytes, bool stays)
    {
        _stays = stays;
        Interlocked.Exchange(ref _left, bytes);
    }

    private volatile bool _stays;

    public void Plug() => _isCut = false;

    private void Cut()
    {
        _isCut = _stays;
        lock (_open)
        {
            _open.ForEach(c => c.Close());
            _open.Clear();
        }
    }

    private async Task ListenAsync()
    {
        try
        {
            while (true)
            {
                var from = await _here.AcceptTcpClientAsync(_end.Token);
                Connections++;
                if (_isCut)
                {
                    from.Close();
                    continue;
                }

                var to = new TcpClient();
                lock (_open)
                {
                    _open.AddRange([from, to]);
                }

                await to.ConnectAsync(_to.Host, _to.Port, _end.Token);
                _ = PassAsync(from, to, counts: false);
                _ = PassAsync(to, from, counts: true);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task PassAsync(TcpClient from, TcpClient to, bool counts)
    {
        try
        {
            var buffer = new byte[64 * 1024];
            var (source, target) = (from.GetStream(), to.GetStream());
            while (await source.ReadAsync(buffer, _end.Token) is > 0 and var got)
            {
                if (counts && Interlocked.Add(ref _left, -got) is <= 0 and var left && left > -got)
                {
                    Cut();
                    return;
                }

                await target.WriteAsync(buffer.AsMemory(0, got), _end.Token);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException) { }
        finally
        {
            from.Close();
            to.Close();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _end.CancelAsync();
        await _listening;
        _here.Stop();
        _stays = true;
        Cut();
        _end.Dispose();
    }
}
