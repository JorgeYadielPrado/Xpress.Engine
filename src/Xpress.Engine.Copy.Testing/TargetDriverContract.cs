namespace Xpress.Engine.Copy.Testing;

/// <summary>
/// Comprueba un driver de destino contra el contrato del motor (<see cref="DriverRule"/>). Sirve con
/// cualquier marco de tests:
/// <code>
/// var failures = await TargetDriverContract.CheckAsync(() =&gt; new MyDriver(emptyFolder));
/// Assert.Empty(failures);
/// </code>
/// La factoría da cada vez un driver sobre un dispositivo vacío y conectado (una carpeta temporal, un
/// teléfono de pruebas…). Escribe ficheros de prueba en él; no toca nada fuera de su raíz.
/// </summary>
public static class TargetDriverContract
{
    private const int Small = 64 * 1024;
    private const int Large = 3 * 1024 * 1024;
    private const int Chunk = 256 * 1024;

    /// <summary>Pasa todas las reglas y devuelve las que no se cumplen (vacío: el driver cumple).</summary>
    public static async Task<IReadOnlyList<DriverContractFailure>> CheckAsync(Func<ITargetDriver> create, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(create);
        var failures = new List<DriverContractFailure>();
        foreach (var (rule, check) in Checks())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!await check(create(), cancellationToken).ConfigureAwait(false))
                    failures.Add(new DriverContractFailure(rule));
            }
            catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                failures.Add(new DriverContractFailure(rule, error.Message));
            }
        }
        return failures;
    }

    private static IEnumerable<(DriverRule, Func<ITargetDriver, CancellationToken, Task<bool>>)> Checks()
    {
        yield return (DriverRule.Present, (d, _) => Task.FromResult(d.RootExists() && d.Responds()));
        yield return (DriverRule.FreeSpace, (d, _) => Task.FromResult(d.FreeSpace() is null or >= 0));
        yield return (DriverRule.Marker, (d, _) => Task.FromResult(Marker(d)));
        yield return (DriverRule.Stat, (d, ct) => Stat(d, ct));
        yield return (DriverRule.Complete, (d, ct) => Complete(d, ct));
        yield return (DriverRule.NoFinalNameUntilComplete, (d, ct) => NoFinalName(d, ct));
        yield return (DriverRule.Abort, (d, ct) => Abort(d, ct));
        yield return (DriverRule.Replace, (d, ct) => Replace(d, ct));
        yield return (DriverRule.CopyPart, (d, ct) => CopyPart(d, ct));
        yield return (DriverRule.Content, (d, ct) => Content(d, ct));
        yield return (DriverRule.EngineCopy, (d, ct) => EngineCopy(d, ct));
    }

    private static bool Marker(ITargetDriver d)
    {
        if (d.ReadMarker() is not null) return false;
        var id = Guid.NewGuid();
        d.WriteMarker(id);
        if (d.ReadMarker() != id || !d.TryReadMarker(out var read) || read != id) return false;
        d.DeleteMarker();
        return d.ReadMarker() is null;
    }

    private static async Task<bool> Stat(ITargetDriver d, CancellationToken ct)
    {
        await WriteAsync(d, "contract/stat.bin", Bytes(Small, 1), ct).ConfigureAwait(false);
        var stats = d.Stat(["contract/missing.bin", "contract/stat.bin", "contract"]);
        return stats.Count == 3 && stats[0] is null && stats[1]?.Length == Small && stats[2] is null;
    }

    private static async Task<bool> Complete(ITargetDriver d, CancellationToken ct)
    {
        var date = new DateTime(2020, 5, 17, 10, 30, 0, DateTimeKind.Utc);
        await WriteAsync(d, "contract/deep/folder/large.bin", Bytes(Large, 2), ct, date).ConfigureAwait(false);
        var stat = d.Stat(["contract/deep/folder/large.bin"])[0];
        if (stat?.Length != Large) return false;
        return !d.Capabilities.SetsDate || (stat.Value.LastWriteUtc - date).Duration() <= TimeSpan.FromSeconds(2);
    }

    private static async Task<bool> NoFinalName(ITargetDriver d, CancellationToken ct)
    {
        var data = Bytes(Large, 3);
        var part = d.OpenPart(Request("contract/half.bin", data.Length));
        await part.WriteAsync(data.AsMemory(0, Chunk), 0, ct).ConfigureAwait(false);
        var visible = d.Stat(["contract/half.bin"])[0] is not null;
        await part.AbortAsync().ConfigureAwait(false);
        return !visible;
    }

    private static async Task<bool> Abort(ITargetDriver d, CancellationToken ct)
    {
        var data = Bytes(Small, 4);
        var part = d.OpenPart(Request("contract/aborted.bin", data.Length));
        await part.WriteAsync(data.AsMemory(0, data.Length / 2), 0, ct).ConfigureAwait(false);
        var removed = await part.AbortAsync().ConfigureAwait(false);
        if (d.Stat(["contract/aborted.bin"])[0] is not null) return false;
        // Borrar un parcial que ya no está (o que quedó) no lanza y dice que ya no está.
        return d.DeletePart(part.Path) && (removed || d.DeletePart(part.Path)) && d.DeletePart("contract/never-was.xpart");
    }

    private static async Task<bool> Replace(ITargetDriver d, CancellationToken ct)
    {
        await WriteAsync(d, "contract/replace.bin", Bytes(Small * 2, 5), ct).ConfigureAwait(false);
        await WriteAsync(d, "contract/replace.bin", Bytes(Small, 6), ct).ConfigureAwait(false);
        return d.Stat(["contract/replace.bin"])[0]?.Length == Small;
    }

    private static async Task<bool> CopyPart(ITargetDriver d, CancellationToken ct)
    {
        var source = Path.Combine(Path.GetTempPath(), "xpress-contract-" + Guid.NewGuid().ToString("N"));
        try
        {
            await File.WriteAllBytesAsync(source, Bytes(Small, 7), ct).ConfigureAwait(false);
            var part = await d.CopyPartAsync(Request("contract/copied.bin", Small), source, null, ct).ConfigureAwait(false);
            await part.CompleteAsync(ct).ConfigureAwait(false);
            return d.Stat(["contract/copied.bin"])[0]?.Length == Small;
        }
        finally
        {
            File.Delete(source);
        }
    }

    private static async Task<bool> Content(ITargetDriver d, CancellationToken ct)
    {
        if (!d.Capabilities.FileSystem) return true;
        var data = Bytes(Large + 123, 8);
        await WriteAsync(d, "contract/content.bin", data, ct).ConfigureAwait(false);
        var written = await File.ReadAllBytesAsync(Path.Combine(d.Root, "contract", "content.bin"), ct).ConfigureAwait(false);
        return written.AsSpan().SequenceEqual(data);
    }

    private static async Task<bool> EngineCopy(ITargetDriver d, CancellationToken ct)
    {
        var source = Directory.CreateTempSubdirectory("xpress-contract-").FullName;
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(source, "Set")).FullName;
            var sizes = new[] { 0, 1, Small, 1024 * 1024 + 1, Large };
            for (var i = 0; i < sizes.Length; i++)
                await File.WriteAllBytesAsync(Path.Combine(folder, $"f{i}.bin"), Bytes(sizes[i], 10 + i), ct).ConfigureAwait(false);

            await using var engine = CopyEngine.Create(new EngineOptions { CopyEmptyFiles = true });
            var target = engine.AddTarget(d);
            var result = await engine.Copy([folder], [target]).Completion.WaitAsync(TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
            if (result.Failed != 0 || result.Completed != sizes.Length) return false;

            var stats = d.Stat([.. sizes.Select((_, i) => $"Set/f{i}.bin")]);
            if (stats.Where((s, i) => s?.Length != sizes[i]).Any()) return false;
            return !d.Capabilities.FileSystem
                || !Directory.EnumerateFiles(d.Root, "*.xpart", SearchOption.AllDirectories).Any();
        }
        finally
        {
            Directory.Delete(source, recursive: true);
        }
    }

    private static async Task WriteAsync(ITargetDriver d, string path, byte[] data, CancellationToken ct, DateTime? date = null)
    {
        var part = d.OpenPart(Request(path, data.Length, date));
        try
        {
            for (var offset = 0; offset < data.Length; offset += Chunk)
                await part.WriteAsync(data.AsMemory(offset, Math.Min(Chunk, data.Length - offset)), offset, ct).ConfigureAwait(false);
            await part.CompleteAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            await part.AbortAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static TargetPartRequest Request(string path, long length, DateTime? date = null) =>
        new(path, length, date ?? new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc), WriteMode.Buffered, VerifyMode.Size);

    private static byte[] Bytes(int length, int seed)
    {
        var data = new byte[length];
        new Random(seed).NextBytes(data);
        return data;
    }
}
