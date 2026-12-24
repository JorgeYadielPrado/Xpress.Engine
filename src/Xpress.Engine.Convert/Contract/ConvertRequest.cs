namespace Xpress.Engine.Convert;

/// <summary>Un fichero que convertir.</summary>
/// <param name="Source">Su ruta completa.</param>
/// <param name="Output">La ruta completa del resultado, con su extensión. Su carpeta se crea si hace falta.</param>
/// <param name="Audio">Qué pista de sonido (<see cref="AudioTrack.Id"/>); null, la que toque por idioma.</param>
/// <param name="Subtitle">Qué subtítulos (<see cref="SubtitleTrack.Id"/>), o <see cref="NoSubtitle"/>; null, los que toquen por idioma.</param>
/// <param name="Overwrite">Si ya hay uno con ese nombre, se cambia por el nuevo cuando está terminado.</param>
/// <param name="ProfileName">Cómo llama al perfil quien lo pide. Solo se guarda para enseñarlo.</param>
internal sealed record ConvertRequest(
    string Source, string Output, ConvertProfile Profile, string? Audio = null, string? Subtitle = null, bool Overwrite = false, string? ProfileName = null)
{
    public const string NoSubtitle = "none";
}

/// <summary>Lo que ocupará.</summary>
/// <param name="IsExact">Con una tasa fija se sabe; por calidad, depende de lo que se vea y es una idea.</param>
internal sealed record SizeEstimate(long Bytes, bool IsExact);

/// <summary>Lo que se sabe de un fichero antes de convertirlo.</summary>
/// <param name="Audio">La pista que iría.</param>
/// <param name="Subtitle">Los subtítulos que irían.</param>
/// <param name="Problem">Por qué no se puede; null si se puede.</param>
/// <param name="Detail">Lo que dijo FFmpeg, si dijo algo.</param>
internal sealed record Analysis(
    MediaFile? Media,
    SizeEstimate? Estimate = null,
    string? Audio = null,
    string? Subtitle = null,
    ConvertProblem? Problem = null,
    string? Detail = null);
