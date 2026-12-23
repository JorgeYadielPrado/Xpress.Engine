using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Xpress.Engine.Host.Tests;

/// <summary>Un cable de red entre dos equipos de prueba, que se puede cortar y volver a poner.</summary>
internal sealed class Cable : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly ConcurrentDictionary<TcpClient, bool> _open = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly int _to;
    private readonly Task _running;
    private long _passed;
    private volatile bool _cut;

    public Cable(int to)
    {
        _to = to;
        _listener.Start();
        _running = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Bytes que pasaron hacia el otro equipo.</summary>
    public long Passed => Interlocked.Read(ref _passed);

    public void Cut()
    {
        _cut = true;
        foreach (var client in _open.Keys) client.Close();
    }

    public void Restore() => _cut = false;

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync(_closing.Token);
                if (_cut) client.Close();
                else _ = PassAsync(client);
            }
        }
        catch (OperationCanceledException)
        {
            return;   // se acabó la prueba
        }
    }

    private async Task PassAsync(TcpClient from)
    {
        using var to = new TcpClient();
        using (from)
        {
            _open[from] = _open[to] = true;
            try
            {
                await to.ConnectAsync(IPAddress.Loopback, _to, _closing.Token);
                await Task.WhenAny(PumpAsync(from, to, count: true), PumpAsync(to, from, count: false));
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
            {
                return;   // cortado
            }
            finally
            {
                _open.TryRemove(from, out _);
                _open.TryRemove(to, out _);
            }
        }
    }

    private async Task PumpAsync(TcpClient from, TcpClient to, bool count)
    {
        var buffer = new byte[64 * 1024];
        try
        {
            int read;
            while ((read = await from.GetStream().ReadAsync(buffer, _closing.Token)) > 0)
            {
                await to.GetStream().WriteAsync(buffer.AsMemory(0, read), _closing.Token);
                if (count) Interlocked.Add(ref _passed, read);
            }
        }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
            return;   // cortado
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync();
        Cut();
        _listener.Stop();
        await _running;
        _closing.Dispose();
    }
}
