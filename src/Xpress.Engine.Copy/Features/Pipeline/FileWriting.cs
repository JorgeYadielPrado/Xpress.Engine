using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Pipeline;

/// <summary>
/// Escribir un fichero en un destino, venga de una lectura compartida o de la suya: llega entero o no queda nada. Cada
/// operación tiene su plazo (<see cref="IoGuard"/>) y se cuenta (<see cref="IWriteMeter"/>); se escribe en orden, y se
/// asegura en el aparato cada poco y al final.
/// </summary>
/// <param name="expected">Lo que va a medir.</param>
internal sealed class FileWriting(PipelineContext io, FileAddress to, long expected)
{
    private readonly IDevice _device = io.Devices.At(to.Destination);
    private readonly SequentialWrite _order = new(expected);
    private IPart? _part;
    private long _unsecured;

    /// <summary>Lo escrito de verdad.</summary>
    public long Written { get; private set; }

    public bool HasStarted => _part is not null;

    /// <summary>Su destino soltó la lectura con el fichero a medias: seguirá por donde iba.</summary>
    public void Pause() => _order.BackTo(Written);

    /// <summary>Ya no va a seguir: quita el parcial, o lo deja apuntado si no se puede.</summary>
    public async Task QuitAsync()
    {
        if (_part is { } part && !await QuitAsync(io, part).ConfigureAwait(false))
        {
            io.Inbox.Post(new PartLeft(to.Target, part.Path));
        }
    }

    /// <summary>Empieza su parcial. El motor nunca crea la raíz de un destino: si no está, el aparato no está.</summary>
    public async Task StartAsync(WriteMode mode, DateTime lastWriteUtc)
    {
        _part = await io.Guard.RunAsync(() =>
        {
            CheckRoot();
            return _device.Writer.Start(to.Destination, expected, mode, lastWriteUtc);
        }, late =>
        {
            late.Discard();
            Answered();
        }).ConfigureAwait(false);
        foreach (var left in _part.Leftovers)
        {
            io.Inbox.Post(new PartLeft(to.Target, left));
        }
    }

    /// <summary>
    /// Contestó lo que se abandonó con el parcial abierto. Ese intento ya falló: el parcial se quita ahora, que mientras se usaba
    /// Windows no deja borrarlo.
    /// </summary>
    private void QuitLate()
    {
        _part!.Discard();
        Answered();
    }

    /// <summary>Lo que se dio por colgado contestó: el destino vuelve a servir.</summary>
    private void Answered() => io.Inbox.Post(new LateAnswer(to.Target));

    /// <summary>Uno pequeño: el aparato lo copia entero de una vez, y no se asegura.</summary>
    public async Task CopyWholeAsync(string source, CancellationToken token)
    {
        await io.Guard.RunAsync(CheckRoot).ConfigureAwait(false);
        _part = await io.Guard.RunAsync(CopyAsync(), late =>
        {
            late.Discard();
            Answered();
        }, expected).ConfigureAwait(false);
        io.Meter.Wrote(to.Target, to.Id, (int)expected, expected);

        async Task<IPart> CopyAsync()
        {
            var size = (int)Math.Min(expected, int.MaxValue);
            await io.BeforeReadAsync(source, size).ConfigureAwait(false);
            await io.BeforeWriteAsync(to.Target, size).ConfigureAwait(false);
            return await _device.Writer.CopyAsync(source, to.Destination, expected, token).ConfigureAwait(false);
        }
    }

    private void CheckRoot()
    {
        if (!_device.Presence.RootExists(to.Root))
        {
            throw new ReasonException(ReasonCode.TargetDisconnected);
        }
    }

    /// <summary>
    /// El trozo siguiente. Al volver, sus bytes ya no se usan, salvo que se abandone (<see cref="AbandonedException"/>): entonces
    /// se usan hasta que se llame a <paramref name="late"/>.
    /// </summary>
    public async Task WriteAsync(ReadOnlyMemory<byte> data, long offset, CancellationToken token, Action? late = null)
    {
        _order.Next(offset, data.Length);
        using (io.Meter.Asks(to.Target))
        {
            await io.Guard.RunAsync(PutAsync(), () =>
            {
                late?.Invoke();
                QuitLate();
            }, data.Length).ConfigureAwait(false);
        }

        io.Meter.Wrote(to.Target, to.Id, data.Length, offset + data.Length);
        _unsecured += data.Length;
        Written = offset + data.Length;

        async Task PutAsync()
        {
            await io.BeforeWriteAsync(to.Target, data.Length).ConfigureAwait(false);
            await _part!.WriteAsync(data, offset, token).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Asegura lo escrito, si ya toca. Aparte de <see cref="WriteAsync"/>, para que quien da los trozos los suelte antes: el
    /// lector los necesita para seguir.
    /// </summary>
    public Task SecureIfDueAsync() => _unsecured >= _part!.SecureEvery ? SecureAsync() : Task.CompletedTask;

    /// <summary>Se escribió todo: se asegura.</summary>
    public Task FinishAsync()
    {
        _order.Complete();
        return SecureAsync();
    }

    private async Task SecureAsync()
    {
        var bytes = _unsecured;
        _unsecured = 0;
        using (io.Meter.Asks(to.Target))
        {
            await io.Guard.RunAsync(_part!.Secure, QuitLate, bytes).ConfigureAwait(false);
        }
    }

    /// <summary>Le da su nombre.</summary>
    /// <param name="stillGood">Lo último que se comprueba antes; si lanza, no se sella.</param>
    public async Task SealAsync(DateTime lastWriteUtc, Action? stillGood = null)
    {
        await io.Guard.FinishAsync(() =>
        {
            stillGood?.Invoke();
            _part!.Seal(lastWriteUtc);
        }, () => _part!.Discard(), _part!.LeftToSeal).ConfigureAwait(false);
        io.Tokens.Close(to.Id);
        io.Inbox.Post(new WriteFinished(to.Id, expected));
    }

    /// <summary>
    /// No llegó: quita el parcial antes de contestar («cancelado» nunca deja nada a medias). Si el aparato se fue con él, se
    /// quitará cuando vuelva.
    /// </summary>
    public static async Task FailedAsync(PipelineContext io, FileAddress to, FileWriting? writing, string source, Exception why)
    {
        if (writing is not null)
        {
            await writing.QuitAsync().ConfigureAwait(false);
        }

        io.Tokens.Close(to.Id);
        var failed = io.Errors.Of(to.Id, why, [to.Destination, source], io.Closing);
        // Un aparato que se va puede dar cualquier error, también uno que parece definitivo: entonces no es del fichero.
        if (failed.Permanent && !await IsThereAsync(io, to).ConfigureAwait(false))
        {
            failed = new WriteFailed(to.Id, ReasonCode.TargetDisconnected, null, Cancelled: false);
        }

        io.Inbox.Post(failed);
    }

    private static async Task<bool> IsThereAsync(PipelineContext io, FileAddress to)
    {
        try
        {
            return await io.Guard.RunAsync(() => io.Devices.At(to.Destination).Presence.RootExists(to.Root)).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            io.Note(e);
            return false;   // no se pudo ni mirar
        }
    }

    /// <summary>También con plazo: un disco colgado no deja ni borrar, y lo suyo no puede quedarse esperando.</summary>
    private static async Task<bool> QuitAsync(PipelineContext io, IPart part)
    {
        try
        {
            if (io.Closing.IsCancellationRequested)
            {
                return part.Discard();
            }

            return await io.Guard.RunAsync(part.Discard).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            io.Note(e);
            return false;   // se queda, y se quitará cuando se pueda: pase lo que pase, hay que contestar
        }
    }
}

/// <summary>A dónde va una copia.</summary>
/// <param name="Root">La raíz del destino.</param>
internal readonly record struct FileAddress(TransferId Id, TargetId Target, string Root, string Destination);
