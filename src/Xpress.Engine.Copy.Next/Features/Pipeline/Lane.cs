using System.Threading.Channels;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// Lo que el lector compartido da a un destino de un fichero: sus trozos, en orden, con sitio para un
/// número fijo. Lo cierra siempre el lector (con la fecha del origen si lo leyó entero, o con el fallo).
/// Si el destino falla, abandona el carril: lo sigue vaciando hasta que el lector lo cierre, así el
/// lector nunca se queda esperando a quien ya no escribe y cada trozo se suelta una vez.
/// </summary>
internal sealed class Lane(LaneSpec spec, int capacity)
{
    private readonly Channel<Block> _channel = Channel.CreateBounded<Block>(new BoundedChannelOptions(capacity)
    {
        SingleReader = true,
        SingleWriter = true,
        FullMode = BoundedChannelFullMode.Wait,
    });

    private volatile bool _abandoned;

    public LaneSpec Spec { get; } = spec;

    /// <summary>El destino sigue queriendo trozos.</summary>
    public bool Alive => !_abandoned;

    /// <summary>La fecha del origen tal como se leyó (vale cuando el lector cerró sin fallo).</summary>
    public DateTime SourceStamp { get; private set; }

    /// <summary>Entrega un trozo; espera si el carril está lleno (el destino va más lento).</summary>
    public ValueTask PublishAsync(Block block, CancellationToken cancellationToken) =>
        _channel.Writer.WriteAsync(block, cancellationToken);

    /// <summary>El lector terminó: con <paramref name="failure"/> null, el fichero llegó entero.</summary>
    public void Close(DateTime sourceStamp, Exception? failure)
    {
        SourceStamp = sourceStamp;
        _channel.Writer.TryComplete(failure);
    }

    /// <summary>Los trozos según llegan. Termina con el fallo del lector, si lo hubo.</summary>
    public IAsyncEnumerable<Block> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);

    /// <summary>El destino deja el carril: suelta lo que hay y lo que llegue hasta que el lector cierre.</summary>
    public async Task AbandonAsync()
    {
        _abandoned = true;
        try
        {
            await foreach (var block in _channel.Reader.ReadAllAsync().ConfigureAwait(false)) block.Release();
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or UnauthorizedAccessException or NotSupportedException)
        {
            // El lector cerró con su fallo: ya no queda nada que soltar.
            while (_channel.Reader.TryRead(out var block)) block.Release();
        }
    }
}
