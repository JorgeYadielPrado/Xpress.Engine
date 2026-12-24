namespace Xpress.Engine.Copy.Tests.Phones;

/// <summary>
/// Lo que cumple un <see cref="ITargetDriver"/> para que el motor copie con él sin perder ni dañar nada. Es el kit de quien escribe uno.
/// </summary>
internal static class DriverContract
{
    private const int _chunk = 64 * 1024;
    private static readonly DateTime _date = new(2020, 5, 17, 10, 30, 0, DateTimeKind.Utc);

    /// <summary>Las reglas que no cumple. Cada una se mira en un aparato vacío y conectado, que da <paramref name="create"/>.</summary>
    public static async Task<IReadOnlyList<string>> BrokenAsync(Func<ITargetDriver> create)
    {
        (string Rule, Func<ITargetDriver, Task<bool>> Check)[] rules =
        [
            ("está y atiende", d => Task.FromResult(d.RootExists() && d.Responds() && d.FreeSpace() is null or >= 0)),
            ("la marca se lee como se escribió", d => Task.FromResult(Marker(d))),
            ("dice lo que hay, en orden", LooksAsync),
            ("entero, con su nombre, su tamaño y su fecha", CompletesAsync),
            ("sin su nombre hasta que está entero", HiddenUntilCompleteAsync),
            ("lo que no acaba se quita", AbortsAsync),
            ("lo nuevo sustituye a lo de antes", ReplacesAsync),
            ("recorre y borra", WalksAsync),
        ];
        var broken = new List<string>();
        foreach (var (rule, check) in rules)
        {
            try
            {
                if (!await check(create()))
                {
                    broken.Add(rule);
                }
            }
            catch (Exception e)
            {
                broken.Add($"{rule}: {e.Message}");
            }
        }
        return broken;
    }

    private static bool Marker(ITargetDriver d)
    {
        if (!d.TryReadMarker(out var none) || none is not null)
        {
            return false;
        }

        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        d.WriteMarker(first);
        if (!d.TryReadMarker(out var read) || read != first)
        {
            return false;
        }

        d.WriteMarker(second);
        return d.TryReadMarker(out read) && read == second;
    }

    private static async Task<bool> LooksAsync(ITargetDriver d)
    {
        await PutAsync(d, "Show/uno.bin", 1_000);
        var seen = d.Stat(["Show/no está.bin", "Show/uno.bin", "Show"]);
        return seen.Count == 3 && seen[0] is null && seen[1]?.Length == 1_000 && seen[2] is null;
    }

    private static async Task<bool> CompletesAsync(ITargetDriver d)
    {
        foreach (var length in new[] { 0, 1, _chunk, 3 * _chunk + 7 })
        {
            await PutAsync(d, $"Show/dentro/más/ñ {length}.bin", length);
            if (d.Stat([$"Show/dentro/más/ñ {length}.bin"])[0] is not { } seen || seen.Length != length)
            {
                return false;
            }

            if (d.Can.KeepsDate && (seen.LastWriteUtc is not { } date || (date - _date).Duration() > TimeSpan.FromSeconds(2)))
            {
                return false;
            }
        }
        return true;
    }

    private static async Task<bool> HiddenUntilCompleteAsync(ITargetDriver d)
    {
        var part = Start(d, "Show/medio.bin", 2 * _chunk);
        await part.WriteAsync(new byte[_chunk], 0, CancellationToken.None);
        // Uno que hace una sola cosa a la vez no puede contestar ahora: se mira al soltarlo.
        var hidden = d.Can.OneThingAtATime || d.Stat(["Show/medio.bin"])[0] is null;
        return await part.AbortAsync() && hidden && part.Path != "Show/medio.bin" && d.Stat(["Show/medio.bin"])[0] is null;
    }

    private static async Task<bool> AbortsAsync(ITargetDriver d)
    {
        var part = Start(d, "Show/no.bin", 2 * _chunk);
        await part.WriteAsync(new byte[_chunk], 0, CancellationToken.None);
        return await part.AbortAsync() && d.Stat([part.Path, "Show/no.bin"]).All(s => s is null) && d.DeletePart(part.Path) && d.DeletePart("Show/nunca.xpart");
    }

    private static async Task<bool> ReplacesAsync(ITargetDriver d)
    {
        await PutAsync(d, "Show/x.bin", 2 * _chunk);
        await PutAsync(d, "Show/x.bin", 10);
        return d.Stat(["Show/x.bin"])[0]?.Length == 10;
    }

    /// <summary>Solo si dice que sabe.</summary>
    private static async Task<bool> WalksAsync(ITargetDriver d)
    {
        if (d.Tree is not { } tree)
        {
            return true;
        }

        await PutAsync(d, "Show/a.bin", 10);
        await PutAsync(d, "Show/dentro/b.bin", 20);
        if (tree.List("no está", recursive: true, hidden: true) is not null)
        {
            return false;
        }

        var all = tree.List("", recursive: true, hidden: true)!;
        if (!all.Where(e => !e.IsFolder && e.Path.StartsWith("Show/", StringComparison.Ordinal)).Select(e => (e.Path, e.Length)).Order().SequenceEqual([("Show/a.bin", 10L), ("Show/dentro/b.bin", 20L)]))
        {
            return false;
        }

        if (!all.Any(e => e is { Path: "Show/dentro", IsFolder: true }))
        {
            return false;
        }

        tree.Delete("Show/dentro/b.bin");
        tree.Delete("Show/dentro");
        return tree.List("Show", recursive: true, hidden: true)!.Select(e => e.Path).SequenceEqual(["Show/a.bin"]);
    }

    private static IDriverPart Start(ITargetDriver d, string path, long length) => d.Start(new DriverWrite(path, length, _date, WriteMode.Buffered), _ => { });

    private static async Task PutAsync(ITargetDriver d, string path, int length)
    {
        var part = Start(d, path, length);
        for (var at = 0; at < length; at += _chunk)
        {
            await part.WriteAsync(new byte[Math.Min(_chunk, length - at)], at, CancellationToken.None);
        }

        await part.CompleteAsync();
    }
}
