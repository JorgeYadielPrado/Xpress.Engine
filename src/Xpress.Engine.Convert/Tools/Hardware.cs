namespace Xpress.Engine.Convert.Tools;

/// <summary>
/// Qué tarjeta comprime de verdad en este equipo: se prueba con unos fotogramas. Que FFmpeg la conozca no dice que esté, ni que su
/// controlador funcione.
/// </summary>
internal sealed class Hardware(ITools tools)
{
    /// <summary>La mejor primero.</summary>
    private static readonly Acceleration[] _candidates =
        OperatingSystem.IsMacOS() ? [Acceleration.Apple]
        : OperatingSystem.IsWindows() ? [Acceleration.Nvidia, Acceleration.Intel, Acceleration.Amd]
        : [Acceleration.Nvidia, Acceleration.Intel];

    private readonly Lock _sync = new();
    private Task<IReadOnlyList<AcceleratedCodec>>? _found;

    /// <summary>Las que sirven. Se prueba una vez; si aún no está FFmpeg, se vuelve a mirar la próxima.</summary>
    public Task<IReadOnlyList<AcceleratedCodec>> FindAsync()
    {
        lock (_sync)
        {
            if (!tools.AreThere)
            {
                return Task.FromResult<IReadOnlyList<AcceleratedCodec>>([]);
            }

            return _found ??= TryAllAsync();
        }
    }

    /// <summary>Con qué se comprime ese códec, según lo pedido y lo que hay.</summary>
    public async Task<Acceleration> ChooseAsync(Acceleration wanted, VideoCodec codec)
    {
        if (wanted == Acceleration.Off || Encoders.Accelerated(_candidates[0], codec) is null)
        {
            return Acceleration.Off;
        }

        var found = (await FindAsync().ConfigureAwait(false)).Where(one => one.Codec == codec).Select(one => one.Acceleration).ToList();
        return wanted != Acceleration.Auto && found.Contains(wanted) ? wanted : found.FirstOrDefault(Acceleration.Off);
    }

    private async Task<IReadOnlyList<AcceleratedCodec>> TryAllAsync()
    {
        var all = from acceleration in _candidates
                  from codec in (VideoCodec[])[VideoCodec.H264, VideoCodec.Hevc]
                  select new AcceleratedCodec(acceleration, codec);
        var tried = await Task.WhenAll(all.Select(async one => (one, Works: await WorksAsync(one).ConfigureAwait(false)))).ConfigureAwait(false);
        return [.. tried.Where(result => result.Works).Select(result => result.one)];
    }

    private async Task<bool> WorksAsync(AcceleratedCodec one)
    {
        string[] arguments =
        [
            "-hide_banner", "-v", "error", "-f", "lavfi", "-i", "color=black:s=640x360:r=25", "-frames:v", "10",
            "-pix_fmt", "yuv420p", "-c:v", Encoders.Accelerated(one.Acceleration, one.Codec)!, "-b:v", "1000k", "-f", "null", "-",
        ];
        return (await tools.RunAsync(new ToolCommand(Tool.Ffmpeg, arguments), CancellationToken.None).ConfigureAwait(false)).IsGood;
    }
}
