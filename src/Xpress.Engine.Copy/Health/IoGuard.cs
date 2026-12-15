namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// Plazo para la E/S de un fichero: el motor nunca se queda esperando a un disco colgado. Si una
/// operación no responde en su plazo, se abandona (sigue vigilada en <see cref="BackgroundWork"/>, y lo
/// que deje al terminar se suelta) y el intento falla con <see cref="ReasonCode.Stalled"/>, que cuenta
/// como reintento. Solo para E/S: las esperas de RAM, pausa o turno no pasan por aquí.
/// <para>No recibe el token de cancelación a propósito: cancelar espera a que la operación en curso
/// termine (cancelar es real), pero tampoco más que el plazo.</para>
/// </summary>
internal sealed class IoGuard(EngineOptions options, BackgroundWork background)
{
    /// <summary>Ritmo mínimo que se le supone a un volcado: el volcado final tiene margen por lo pendiente.</summary>
    private const double FlushBytesPerSecond = 512 * 1024;

    private int _abandoned;

    /// <summary>Operaciones abandonadas por no responder (para diagnóstico y pruebas).</summary>
    public int Abandoned => Volatile.Read(ref _abandoned);

    /// <summary>El plazo de una operación de E/S.</summary>
    public TimeSpan Limit => options.StallTimeout;

    /// <summary>El plazo de un volcado de <paramref name="pending"/> bytes: el normal más lo que tarda a 512 KB/s.</summary>
    public TimeSpan LimitForFlush(long pending) => options.StallTimeout + TimeSpan.FromSeconds(Math.Max(0, pending) / FlushBytesPerSecond);

    public Task RunAsync(ValueTask op) => RunAsync(op.AsTask(), Limit);

    public async Task RunAsync(Task op, TimeSpan limit)
    {
        try { await op.WaitAsync(limit).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            Abandon(op);
            throw Stalled(limit);
        }
    }

    public Task<T> RunAsync<T>(ValueTask<T> op, Action<T>? release = null) => RunAsync(op.AsTask(), Limit, release);

    /// <summary>Como <see cref="RunAsync(Task, TimeSpan)"/>; si se abandona y luego termina bien, <paramref name="release"/> suelta lo que devolvió.</summary>
    public async Task<T> RunAsync<T>(Task<T> op, TimeSpan limit, Action<T>? release = null)
    {
        try { return await op.WaitAsync(limit).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            Abandon(op);
            if (release is not null) background.AddAbandoned(ReleaseLateAsync(op, release));
            throw Stalled(limit);
        }
    }

    // ---- Las operaciones del motor, cada una con su plazo ----

    /// <summary>Abre un fichero de origen para leerlo (en otro hilo: abrir también se cuelga).</summary>
    public Task<Microsoft.Win32.SafeHandles.SafeFileHandle> OpenSourceAsync(string path) =>
        RunAsync(Task.Run(() => File.OpenHandle(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, FileOptions.Asynchronous | FileOptions.SequentialScan)), Limit, h => h.Dispose());

    /// <summary>Lee un trozo del origen. Si se abandona y vuelve, el trozo se suelta (RAM a su sitio).</summary>
    public Task<Block> ReadAsync(IEngineIo io, Microsoft.Win32.SafeHandles.SafeFileHandle source, string path, long offset, int size, RamBudget budget, CancellationToken ct)
    {
        return RunAsync(Read(), Limit, ReleaseBlock);

        async Task<Block> Read()
        {
            await io.BeforeReadAsync(path, size).ConfigureAwait(false);
            return await Block.ReadAsync(source, offset, size, budget, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Escribe un trozo en el parcial. La escritura marca el búfer en uso hasta terminar de verdad:
    /// si se abandona por atasco y quien llama suelta el bloque, el búfer no vuelve al pool (ni se
    /// libera, si es nativo) mientras el sistema aún lo lee.
    /// </summary>
    public async Task WriteAsync(IEngineIo io, Target target, ITargetPart part, Block block, CancellationToken ct)
    {
        var inFlight = await EnterWriteAsync(target, ct).ConfigureAwait(false);
        block.BeginUse();
        await RunAsync(Write(), Limit).ConfigureAwait(false);

        async Task Write()
        {
            using var _ = inFlight;
            try
            {
                await io.BeforeWriteAsync(target, block.Length).ConfigureAwait(false);
                await part.WriteAsync(block.Data, block.Offset, ct).ConfigureAwait(false);
            }
            finally
            {
                block.EndUse();
            }
        }
    }

    /// <summary>
    /// Entra a escribir en el destino: primero se cuenta y luego se mira si hay un borrado en curso (en
    /// ese orden, el borrado que empieza a la vez lo ve contado y lo espera). Si lo hay, se descuenta y
    /// espera a que acabe, fuera del plazo de E/S: esperar un borrado no es una escritura colgada.
    /// </summary>
    private static async Task<TargetWork.InFlight> EnterWriteAsync(Target target, CancellationToken ct)
    {
        while (true)
        {
            var inFlight = target.Work.Writing();
            if (!target.PauseState.DeleteStopsWrites) return inFlight;
            inFlight.Dispose();
            await target.PauseState.WaitDeleteAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>Abre el parcial de una transferencia. Si se abandona y vuelve, se cancela.</summary>
    public Task<ITargetPart> OpenPartAsync(Transfer t, Action<string> leftover) =>
        RunAsync(Task.Run(() => PartFiles.Open(t, leftover)), Limit, AbortLate);

    /// <summary>Copia entero un fichero pequeño a su parcial. Si se abandona y vuelve, se cancela.</summary>
    /// <paramref name="before"/> (los puntos de observación de las pruebas) va dentro del plazo.
    public async Task<ITargetPart> CopyPartAsync(Transfer t, string source, Action<string> leftover, CancellationToken ct, Func<Task> before)
    {
        var inFlight = await EnterWriteAsync(t.Target, ct).ConfigureAwait(false);
        return await RunAsync(Copy(), LimitForFlush(t.File.Length), AbortLate).ConfigureAwait(false);

        async Task<ITargetPart> Copy()
        {
            using var _ = inFlight;
            await before().ConfigureAwait(false);
            return await Task.Run(() => PartFiles.CopyAsync(t, source, leftover, ct).AsTask(), ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Sella y renombra. Fuera de Windows se volcó cada 16 MB y queda como mucho eso; en Windows, todo
    /// lo escrito puede estar aún en la caché: el plazo crece con lo que falta por volcar.
    /// </summary>
    public async Task CompleteAsync(Target target, ITargetPart part, long length, CancellationToken ct)
    {
        var inFlight = await EnterWriteAsync(target, ct).ConfigureAwait(false);
        await RunAsync(Complete(), LimitForFlush(OperatingSystem.IsWindows() ? length : Math.Min(length, 16L * 1024 * 1024))).ConfigureAwait(false);

        async Task Complete()
        {
            using var _ = inFlight;
            await part.CompleteAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>Cancela un parcial: <see cref="ITargetPart.AbortAsync"/> con plazo. Nunca lanza; si no responde, el parcial queda como resto.</summary>
    public async Task<bool> AbortAsync(ITargetPart part)
    {
        try { return await RunAsync(part.AbortAsync().AsTask(), Limit).ConfigureAwait(false); }
        catch (ReasonIOException e) when (e.Code == ReasonCode.Stalled) { return false; }
    }

    /// <summary>Pone la marca de sesión con plazo (escribirla también es E/S).</summary>
    public Task EnsureMarkerAsync(SessionMarkerService markers, Target target)
    {
        if (!target.Config.SessionMarker) return Task.CompletedTask;
        return RunAsync(Task.Run(() => markers.Ensure(target, Limit)), Limit);
    }

    private static void ReleaseBlock(Block block)
    {
        block.SetReferences(1);
        block.Release();
    }

    private void AbortLate(ITargetPart part) => background.AddAbandoned(ObserveAsync(part.AbortAsync().AsTask()));

    private static ReasonIOException Stalled(TimeSpan limit) => new(ReasonCode.Stalled, (int)Math.Ceiling(limit.TotalSeconds));

    private void Abandon(Task op)
    {
        Interlocked.Increment(ref _abandoned);
        background.AddAbandoned(ObserveAsync(op));
    }

    /// <summary>Lo abandonado se espera para que su error no quede sin observar. Nunca lanza.</summary>
    private static async Task ObserveAsync(Task op)
    {
        try { await op.ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or ObjectDisposedException)
        {
            // Su intento ya se dio por fallido y su parcial se borra aparte: este error ya no cambia nada.
            _ = e;
        }
    }

    private static async Task ReleaseLateAsync<T>(Task<T> op, Action<T> release)
    {
        try { release(await op.ConfigureAwait(false)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or ObjectDisposedException)
        {
            // Terminó con error: no devolvió nada que soltar.
            _ = e;
        }
    }
}
