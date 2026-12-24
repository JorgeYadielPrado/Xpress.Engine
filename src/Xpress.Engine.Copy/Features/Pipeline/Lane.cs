using System.Threading.Channels;

namespace Xpress.Engine.Copy.Features.Pipeline;

/// <summary>
/// Lo que un lector da a un destino de un fichero: sus trozos, en orden, con sitio para un
/// número fijo. Lo cierra siempre el lector (con la fecha del origen si lo leyó entero, o con el fallo).
/// Si el destino falla, abandona el carril: lo sigue vaciando hasta que el lector lo cierre, así el
/// lector nunca se queda esperando a quien ya no escribe y cada trozo se suelta una vez.
/// </summary>
/// <param name="line">El destino: si está parado y la RAM que ocupa.</param>
/// <param name="token">Corta lo que se escribe por él.</param>
internal sealed class Lane(LaneSpec spec, TargetLine line, CancellationToken token)
{
    private readonly Channel<Block> _channel = Channel.CreateBounded<Block>(new BoundedChannelOptions(spec.Capacity)
    {
        SingleReader = true,
        SingleWriter = true,
        FullMode = BoundedChannelFullMode.Wait,
    });

    private readonly TaskCompletionSource<Stamp> _source = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _abandoned;

    public LaneSpec Spec { get; } = spec;

    public CancellationToken Token { get; } = token;

    /// <summary>El destino sigue queriendo trozos.</summary>
    public bool Alive => !_abandoned;

    /// <summary>Cómo es el origen, en cuanto el lector lo mira; o su fallo.</summary>
    public Task<Stamp> Source => _source.Task;

    /// <summary>La fecha del origen tal como se leyó (vale cuando el lector cerró sin fallo).</summary>
    public DateTime SourceStamp { get; private set; }

    public void Opened(Stamp source) => _source.TrySetResult(source);

    /// <summary>El lector empieza o deja de esperar por este destino. Contesta si estorba: está parado.</summary>
    public bool Await(bool waiting) => line.Await(waiting);

    /// <summary>Hace algo en el destino. Si está parado, espera a que siga.</summary>
    public Task WhenOpenAsync(Func<Task> operation) => line.Hold.RunAsync(operation, Token);

    /// <summary>Con la RAM limitada, espera a que a su destino le quepa otro trozo.</summary>
    public ValueTask WaitForRoomAsync(int size, CancellationToken cancellationToken) =>
        Spec.MaxHeld is { } cap ? line.Ram.WaitForRoomAsync(size, cap, () => Alive, cancellationToken) : ValueTask.CompletedTask;

    /// <summary>Entrega un trozo; espera si el carril está lleno (el destino va más lento).</summary>
    public async ValueTask PublishAsync(Block block, CancellationToken cancellationToken)
    {
        line.Ram.Take(block.Length);
        try
        {
            await _channel.Writer.WriteAsync(block, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            line.Ram.Give(block.Length);
            throw;
        }
    }

    /// <summary>El destino ya no necesita ese trozo. Una sola vez por cada uno.</summary>
    public void Release(Block block)
    {
        var bytes = block.Length;   // al soltarlo puede pasar a otro
        block.Release();
        line.Ram.Give(bytes);
    }

    /// <summary>
    /// Un trozo que se quedó en una escritura colgada: no cuenta ya para su destino (lo siguiente no puede esperar por él). El
    /// trozo lo suelta ella al volver.
    /// </summary>
    public void LeaveBehind(int bytes) => line.Ram.Give(bytes);

    /// <summary>El lector terminó: con <paramref name="failure"/> null, el fichero llegó entero.</summary>
    public void Close(DateTime sourceStamp, Exception? failure)
    {
        SourceStamp = sourceStamp;
        if (failure is not null && _source.TrySetException(failure))
        {
            _ = _source.Task.Exception;   // quizá ya nadie lo mira
        }

        _channel.Writer.TryComplete(failure);
    }

    /// <summary>Los trozos según llegan. Termina con el fallo del lector, si lo hubo.</summary>
    public IAsyncEnumerable<Block> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);

    /// <summary>El destino deja el carril: suelta lo que hay y lo que llegue hasta que el lector cierre.</summary>
    public async Task AbandonAsync()
    {
        _abandoned = true;
        line.Ram.Recheck();
        try
        {
            await foreach (var block in _channel.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                Release(block);
            }
        }
        catch (Exception)
        {
            // El lector cerró con su fallo, sea el que sea (ya lo contó él): solo falta soltar lo que quede.
            while (_channel.Reader.TryRead(out var block))
            {
                Release(block);
            }
        }
    }
}
