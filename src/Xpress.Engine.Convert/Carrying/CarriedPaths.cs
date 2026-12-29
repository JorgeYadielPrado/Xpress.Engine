namespace Xpress.Engine.Convert.Carrying;

/// <summary>
/// Las rutas de una cola, vistas desde su fichero. Un disco cambia de letra, de equipo y hasta de sistema: lo que está en el mismo que el fichero se
/// busca desde él, y la ruta entera solo vale si eso falla.
/// </summary>
internal sealed class CarriedPaths(string file)
{
    private static readonly char[] _separators = ['/', '\\'];

    private readonly string _here = Path.GetDirectoryName(Path.GetFullPath(file))!;
    private readonly string[] _disks = [.. DriveInfo.GetDrives().Select(disk => disk.Name).OrderByDescending(name => name.Length)];

    public CarriedVideo Pack(ConvertRequest request, string under) =>
        new(request, FromHere(request.Source), FromHere(request.Output), request.Profile.Watermark is { } mark ? FromHere(mark.Image) : null, under);

    /// <returns>Dónde está aquí; null si no está.</returns>
    public string? FindSource(CarriedVideo video) => Find(video.SourceFromHere, video.Request.Source);

    /// <returns>Su marca de agua, si lleva y no está.</returns>
    public string? MissingImage(CarriedVideo video) =>
        video.Request.Profile.Watermark is { } mark && Find(video.ImageFromHere, mark.Image) is null ? mark.Image : null;

    /// <summary>Está en el disco del fichero, y ahí salía.</summary>
    public bool CanStay(CarriedVideo video) => ToHere(video.SourceFromHere) is { } source && File.Exists(source) && ToHere(video.OutputFromHere) is not null;

    /// <summary>El mismo encargo, con las rutas de este equipo.</summary>
    /// <param name="source">Dónde está aquí.</param>
    public ConvertRequest Unpack(CarriedVideo video, string source, CarryPlace place, string? folder)
    {
        var (request, beside) = (video.Request, Path.GetDirectoryName(source)!);
        var mark = request.Profile.Watermark;
        return request with
        {
            Source = source,
            Output = place switch
            {
                CarryPlace.Same => ToHere(video.OutputFromHere)!,
                CarryPlace.Beside => Path.Combine(beside, NameOf(video.Under)),
                _ => Inside(folder!, video.Under),
            },
            // Un subtítulo suelto se pide por su ruta, y siempre está junto al vídeo.
            SubtitleTracks = request.SubtitleTracks?.Select(track => track.IndexOfAny(_separators) < 0 ? track : Path.Combine(beside, NameOf(track))).ToList(),
            Profile = mark is null ? request.Profile : request.Profile with { Watermark = mark with { Image = Find(video.ImageFromHere, mark.Image) ?? mark.Image } },
        };
    }

    /// <summary>Dónde sale cada uno dentro de la carpeta que comparten todos, para repetir sus subcarpetas en otra.</summary>
    public static IEnumerable<string> Under(IReadOnlyList<string> outputs)
    {
        var shared = Path.GetDirectoryName(outputs[0])!;
        while (outputs.Any(output => !IsInside(shared, output)))
        {
            if (Path.GetDirectoryName(shared) is not { } above)
            {
                return outputs.Select(output => Path.GetFileName(output));   // son de discos distintos
            }

            shared = above;
        }

        return outputs.Select(output => Plain(Path.GetRelativePath(shared, output)));
    }

    public static string NameOf(string path) => path[(path.LastIndexOfAny(_separators) + 1)..];

    private string? Find(string? fromHere, string full) =>
        ToHere(fromHere) is { } here && File.Exists(here) ? here
        : Path.IsPathFullyQualified(full) && File.Exists(full) ? full
        : null;

    private string? FromHere(string path) =>
        string.Equals(DiskOf(path), DiskOf(_here), StringComparison.OrdinalIgnoreCase) ? Plain(Path.GetRelativePath(_here, path)) : null;

    private string? ToHere(string? fromHere) => fromHere is null || Path.IsPathRooted(fromHere) ? null : Path.GetFullPath(Path.Combine(_here, fromHere));

    /// <summary>El de más adentro que la contiene: en macOS y Linux un disco es una carpeta más.</summary>
    private string? DiskOf(string path) => _disks.FirstOrDefault(disk => IsInside(disk, path)) ?? Path.GetPathRoot(path);

    /// <summary>El fichero viene de fuera: no puede sacar nada de la carpeta que se eligió.</summary>
    private static string Inside(string folder, string under)
    {
        var path = Path.GetFullPath(Path.Combine(folder, under));
        return IsInside(Path.GetFullPath(folder), path) ? path : Path.Combine(folder, NameOf(under));
    }

    private static bool IsInside(string folder, string path) =>
        path.StartsWith(Path.TrimEndingDirectorySeparator(folder) is var bare && Path.EndsInDirectorySeparator(bare) ? bare : bare + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    private static string Plain(string path) => path.Replace(Path.DirectorySeparatorChar, '/');
}
